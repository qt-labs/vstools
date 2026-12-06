// Copyright (C) 2025 The Qt Company Ltd.
// SPDX-License-Identifier: LicenseRef-Qt-Commercial OR GPL-3.0-only WITH Qt-GPL-exception-1.0

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Threading;

namespace QtVsTools.Core.Common
{
    using Options;

    public abstract class SettingsBase<T>
    {
        public TV GetValue<TV>(Expression<Func<TV>> propertyByRef) =>
            GetValue(GetPropertyInfo(propertyByRef)) is TV value ? value : default;

        public void SetValue<TV>(Expression<Func<TV>> propertyByRef, object value) =>
            SetValue(GetPropertyInfo(propertyByRef), value);

        /// <summary>
        /// Value of a property with a <see cref="SettingsAttribute"/>, converted from its stored
        /// form to the property type; <c>null</c> for other properties.
        /// </summary>
        public object GetValue(PropertyInfo property)
        {
            if (!TryGetAttributeKey(property, out (string Key, object) tuple))
                return null;
            if (!Settings.TryGetValue(tuple.Key, out var value))
                return null;

            var type = property.PropertyType;
            if (type == typeof(bool) && value is int number)
                return number == 1;
            if (type == typeof(QtOptionsPage.Timeout) && value is int timeout)
                return (QtOptionsPage.Timeout)timeout;
            if (type.IsEnum && value is string enumerator)
                return Enum.Parse(type, enumerator);
            return type.IsInstanceOfType(value) ? value : null;
        }

        public void SetValue(PropertyInfo property, object value)
        {
            if (TryGetAttributeKey(property, out (string Key, object) tuple))
                Settings[tuple.Key] = value;
        }

        public abstract void SaveSettings();

        /// <summary>
        /// Reads the stored settings again: another Visual Studio instance, for example the
        /// other major version, may have changed them, and <see cref="SaveSettings"/> writes
        /// all values. Raises <see cref="Changed"/> if a value differs.
        /// </summary>
        public void Reload()
        {
            InitializedEvent.Wait();
            var changed = false;
            foreach (var pair in LoadSettings()) {
                if (Settings.TryGetValue(pair.Key, out var current)
                    && Equals(ToStored(current), ToStored(pair.Value))) {
                    continue;
                }
                Settings[pair.Key] = pair.Value;
                changed = true;
            }
            if (changed)
                OnChanged();
        }

        /// <summary>
        /// Raised after <see cref="SaveSettings"/> wrote the settings or <see cref="Reload"/>
        /// found them changed.
        /// </summary>
        public event EventHandler Changed;

        protected void OnChanged() => Changed?.Invoke(this, EventArgs.Empty);
        protected abstract Dictionary<string, object> LoadSettings();

        /// <summary> A value in the form the registry returns it. </summary>
        private static object ToStored(object value) => value switch
        {
            bool flag => flag ? 1 : 0,
            QtOptionsPage.Timeout timeout => Convert.ToInt32(timeout),
            Enum enumerator => enumerator.ToString(),
            _ => value
        };

        protected void Initialize()
        {
            Settings = new ConcurrentDictionary<string, object>(LoadSettings());
            InitializedEvent.Set();
        }

        protected static bool TryGetAttributeKey(MemberInfo property, out (string, object) tuple)
        {
            tuple = (null, null);
            if (Attribute.IsDefined(property, typeof(SettingsAttribute))) {
                var attributes = property.GetCustomAttributes(typeof(SettingsAttribute), false)
                    .OfType<SettingsAttribute>().ToList();
                if (attributes.FirstOrDefault() is { } attribute)
                    tuple = (attribute.Key, attribute.DefaultValue);
            }
            return !string.IsNullOrEmpty(tuple.Item1);
        }

        protected readonly ManualResetEventSlim InitializedEvent = new(false);
        protected ConcurrentDictionary<string, object> Settings { get; private set; }

        private static PropertyInfo GetPropertyInfo<TV>(Expression<Func<TV>> propertyByRef)
        {
            if (propertyByRef.Body is not MemberExpression memberExpression)
                throw new ArgumentException("Expression must be a member access expression.");

            if (memberExpression.Member is not PropertyInfo property)
                throw new ArgumentException("Expression must be a property access expression.");

            var declaringType = property.DeclaringType;
            if (declaringType == null || !typeof(T).IsAssignableFrom(declaringType))
                throw new ArgumentException($"Property must be declared in a subclass of {nameof(T)}.");

            return property;
        }
    }
}
