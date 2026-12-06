// Copyright (C) 2026 The Qt Company Ltd.
// SPDX-License-Identifier: LicenseRef-Qt-Commercial OR GPL-3.0-only WITH Qt-GPL-exception-1.0

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.Threading;
using Microsoft.VisualStudio.Utilities.UnifiedSettings;

namespace QtVsTools.Core.Options
{
    using Common;

    /// <summary>
    /// Backs external settings regions of Visual Studio 2026 and later with the settings of an
    /// options page that a <see cref="SettingsBase{T}"/> stores in the registry, the store that
    /// the Visual Studio 2022 options page and Qt/MSBuild read as well.
    /// </summary>
    /// <remarks>
    /// The moniker of a setting is the camel-case name of the <typeparamref name="TPage"/>
    /// property with the <see cref="SettingsAttribute"/>, so registration.json and the options
    /// page cannot drift apart unnoticed (see the tests). Derived classes add settings that are
    /// not stored that way. Changes stay pending until the settings page commits them. A save
    /// of the store from elsewhere refreshes the settings page, which therefore needs no
    /// Refresh button ("realtimeNotifications" in registration.json). Enums appear as their
    /// names; a string setting without default appears as an empty string.
    /// </remarks>
    public abstract class RegistrySettingsProvider<TPage> : ICachingExternalSettingsProvider
    {
        private readonly Func<SettingsBase<TPage>> createStore;
        private SettingsBase<TPage> store;
        private int committing;
        private readonly object pendingLock = new();
        private readonly Dictionary<string, object> pending = new();

        protected RegistrySettingsProvider(Func<SettingsBase<TPage>> store)
        {
            createStore = store;
        }

        /// <summary> The registry-backed settings by moniker. </summary>
        public static IReadOnlyDictionary<string, PropertyInfo> Settings { get; } =
            typeof(TPage)
                .GetProperties(BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance)
                .Where(property => Attribute.IsDefined(property, typeof(SettingsAttribute)))
                .ToDictionary(property => ToMoniker(property.Name));

        public event EventHandler<ExternalSettingsChangedEventArgs> SettingValuesChanged;

        public event EventHandler<EnumSettingChoicesChangedEventArgs> EnumSettingChoicesChanged
        {
            add { }
            remove { }
        }

        public event EventHandler<DynamicMessageTextChangedEventArgs> DynamicMessageTextChanged
        {
            add { }
            remove { }
        }

        public event EventHandler ErrorConditionResolved
        {
            add { }
            remove { }
        }

        public Task<ExternalSettingOperationResult<T>> GetValueAsync<T>(string moniker,
            CancellationToken cancellationToken) where T : notnull
        {
            object value;
            lock (pendingLock)
                pending.TryGetValue(moniker, out value);

            if (value == null && !TryReadValue(moniker, out value))
                return Task.FromResult(Failure<T>($"Unknown setting '{moniker}'."));

            if (value is T typed)
                return ExternalSettingOperationResult.SuccessResultTask(typed);
            if (TryConvertResult<T>(value, out var converted))
                return ExternalSettingOperationResult.SuccessResultTask(converted);
            try {
                return ExternalSettingOperationResult.SuccessResultTask(
                    (T)Convert.ChangeType(value, typeof(T), CultureInfo.InvariantCulture));
            } catch (Exception exception) when (exception is InvalidCastException
                or FormatException or OverflowException) {
                return Task.FromResult(Failure<T>(
                    $"Setting '{moniker}' is not a {typeof(T).Name}."));
            }
        }

        public Task<ExternalSettingOperationResult> SetValueAsync<T>(string moniker, T value,
            CancellationToken cancellationToken) where T : notnull
        {
            string error;
            if (Settings.TryGetValue(moniker, out var property)) {
                error = TryConvertFromExternal(value, property, out var converted)
                    ? Validate(moniker, converted)
                    : $"Invalid value for setting '{moniker}'.";
            } else if (!TryValidateOther(moniker, value, out error)) {
                error ??= $"Unknown setting '{moniker}'.";
            }
            if (error != null) {
                return Task.FromResult<ExternalSettingOperationResult>(
                    new ExternalSettingOperationResult.Failure(error,
                        ExternalSettingsErrorScope.SingleSettingOnly, isTransient: false));
            }

            lock (pendingLock)
                pending[moniker] = value;
            return ExternalSettingOperationResult.SuccessResultTask();
        }

        public async Task<ExternalSettingOperationResult> CommitPendingChangesAsync(
            CancellationToken cancellationToken)
        {
            KeyValuePair<string, object>[] changes;
            lock (pendingLock) {
                changes = pending.ToArray();
                pending.Clear();
            }
            if (changes.Length == 0)
                return ExternalSettingOperationResult.Success.Instance;

            try {
                // Setting an environment variable of the user waits until all windows have
                // handled the change notification.
                await TaskScheduler.Default;
                var settings = Store;
                foreach (var change in changes) {
                    if (Settings.TryGetValue(change.Key, out var property)) {
                        if (TryConvertFromExternal(change.Value, property, out var value))
                            settings.SetValue(property, value);
                    } else {
                        CommitOther(change.Key, change.Value);
                    }
                }
                // The page already shows what it commits; refreshing it now makes it compare
                // its edit with the store and report a conflict for any difference.
                Interlocked.Increment(ref committing);
                try {
                    settings.SaveSettings();
                } finally {
                    Interlocked.Decrement(ref committing);
                }
                await OnCommittedAsync(changes.Select(change => change.Key).ToList(),
                    cancellationToken);
            } catch (Exception exception) {
                exception.Log();
                return new ExternalSettingOperationResult.Failure(exception.Message,
                    ExternalSettingsErrorScope.EntireRegion, isTransient: true);
            }

            return ExternalSettingOperationResult.Success.Instance;
        }

        /// <remarks>
        /// The settings page calls this when it opens and before it stores a change, and
        /// reports a conflict if the store then differs from what it last read or stored.
        /// </remarks>
        public Task<ExternalSettingOperationResult> RefreshCacheAsync(
            CancellationToken cancellationToken)
        {
            lock (pendingLock)
                pending.Clear();
            try {
                Store.Reload();
            } catch (Exception exception) {
                exception.Log();
            }
            SettingValuesChanged?.Invoke(this, ExternalSettingsChangedEventArgs.SomeOrAll);
            return ExternalSettingOperationResult.SuccessResultTask();
        }

        public Task<string> GetMessageTextAsync(string messageId,
            CancellationToken cancellationToken) => Task.FromResult(string.Empty);

        public virtual Task<ExternalSettingOperationResult<IReadOnlyList<EnumChoice>>>
            GetEnumChoicesAsync(string enumSettingMoniker, CancellationToken cancellationToken)
        {
            return ExternalSettingOperationResult
                .SuccessResultTask<IReadOnlyList<EnumChoice>>(Array.Empty<EnumChoice>());
        }

        /// <summary>
        /// Runs for the button that a region shows for a %placeholder% in its
        /// backingStoreDescription.
        /// </summary>
        public virtual Task OpenBackingStoreAsync(CancellationToken cancellationToken) =>
            Task.CompletedTask;

        /// <summary>
        /// The value the settings page shows: a pending change, or the stored value.
        /// </summary>
        protected object GetCurrentValue(string moniker)
        {
            lock (pendingLock) {
                if (pending.TryGetValue(moniker, out var value))
                    return value;
            }
            return TryReadValue(moniker, out var stored) ? stored : null;
        }

        /// <summary>
        /// Stores a setting that a button of the settings page changed. The page does not
        /// treat such a change as an edit of its own, so it must not stay pending; the save
        /// refreshes the page.
        /// </summary>
        protected async Task StoreValueAsync(string moniker, object value,
            CancellationToken cancellationToken)
        {
            lock (pendingLock)
                pending.Remove(moniker);
            await TaskScheduler.Default;
            CommitOther(moniker, value);
            Store.SaveSettings();
            await OnCommittedAsync(new[] { moniker }, cancellationToken);
        }

        /// <summary>
        /// The stored value of a setting, in the form registration.json declares.
        /// </summary>
        public bool TryReadValue(string moniker, out object value)
        {
            if (!Settings.TryGetValue(moniker, out var property))
                return TryReadOther(moniker, out value);

            var stored = Store.GetValue(property)
                ?? property.GetCustomAttribute<SettingsAttribute>().DefaultValue;
            value = ToExternal(stored, property.PropertyType);
            return true;
        }

        /// <summary> Reads a setting that is not a property of the options page. </summary>
        protected virtual bool TryReadOther(string moniker, out object value)
        {
            value = null;
            return false;
        }

        /// <summary>
        /// Checks a converted value of a property of the options page beyond its type;
        /// returns the reason why it is invalid, or <c>null</c>.
        /// </summary>
        protected virtual string Validate(string moniker, object value) => null;

        /// <summary>
        /// Checks the value of a setting that is not a property of the options page; sets
        /// <paramref name="error"/> to explain an invalid value.
        /// </summary>
        protected virtual bool TryValidateOther(string moniker, object value, out string error)
        {
            error = null;
            return false;
        }

        /// <summary>
        /// Stores a validated setting that is not a property of the options page.
        /// </summary>
        protected virtual void CommitOther(string moniker, object value)
        { }

        /// <summary> Runs after the changed settings were stored. </summary>
        protected virtual Task OnCommittedAsync(IReadOnlyList<string> monikers,
            CancellationToken cancellationToken) => Task.CompletedTask;

        /// <summary>
        /// Converts a value that has no common conversion to <typeparamref name="T"/>.
        /// </summary>
        protected virtual bool TryConvertResult<T>(object value, out T result)
        {
            result = default;
            return false;
        }

        public static object ToExternal(object value, Type type)
        {
            if (type == typeof(QtOptionsPage.Timeout))
                return value == null ? 0 : (int)(uint)(QtOptionsPage.Timeout)value;
            if (type.IsEnum)
                return value?.ToString() ?? Enum.GetNames(type).First();
            if (type == typeof(string))
                return value as string ?? "";
            return value;
        }

        public static bool TryConvertFromExternal(object value, PropertyInfo property,
            out object result)
        {
            result = null;
            var type = property.PropertyType;
            try {
                if (type == typeof(QtOptionsPage.Timeout)) {
                    var number = Convert.ToInt32(value, CultureInfo.InvariantCulture);
                    if (number < 0)
                        return false;
                    result = (QtOptionsPage.Timeout)(uint)number;
                } else if (type.IsEnum) {
                    if (value is not string name || !Enum.GetNames(type).Contains(name))
                        return false;
                    result = Enum.Parse(type, name);
                } else if (type == typeof(bool)) {
                    if (value is not bool flag)
                        return false;
                    result = flag;
                } else if (type == typeof(int)) {
                    result = Convert.ToInt32(value, CultureInfo.InvariantCulture);
                } else if (type == typeof(string)) {
                    if (value is not string text)
                        return false;
                    // An empty value restores a setting without default.
                    var hasDefault = property.GetCustomAttribute<SettingsAttribute>()
                        .DefaultValue != null;
                    result = hasDefault || !string.IsNullOrWhiteSpace(text) ? text : null;
                } else {
                    return false;
                }
                return true;
            } catch (Exception exception) when (exception is InvalidCastException
                or FormatException or OverflowException) {
                return false;
            }
        }

        /// <summary>
        /// The store, created on first use: the registry path depends on the root suffix of
        /// Visual Studio, which the package reads during its initialization.
        /// </summary>
        private SettingsBase<TPage> Store
        {
            get
            {
                lock (pendingLock) {
                    if (store != null)
                        return store;

                    store = createStore();
                    store.Changed += (_, _) =>
                    {
                        if (Volatile.Read(ref committing) == 0) {
                            SettingValuesChanged?.Invoke(this,
                                ExternalSettingsChangedEventArgs.SomeOrAll);
                        }
                    };
                    return store;
                }
            }
        }

        private static string ToMoniker(string name) =>
            char.ToLowerInvariant(name[0]) + name.Substring(1);

        private static ExternalSettingOperationResult<T> Failure<T>(string message)
        {
            return new ExternalSettingOperationResult<T>.Failure(message,
                ExternalSettingsErrorScope.SingleSettingOnly, isTransient: false);
        }
    }
}
