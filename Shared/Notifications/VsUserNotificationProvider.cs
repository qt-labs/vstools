// Copyright (C) 2026 The Qt Company Ltd.
// SPDX-License-Identifier: LicenseRef-Qt-Commercial OR LGPL-3.0-only

#nullable enable

using System;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace Qt.VisualStudio.Shared.Notifications
{
    /// <summary>
    /// Receives the callbacks of the Notifications tool window for the notifications of the
    /// extension.
    /// </summary>
    /// <remarks>
    /// Public, unlike the other shared types: the adapter that
    /// <see cref="VsUserNotificationProviderAdapterFactory"/> emits into a dynamic assembly calls
    /// it, and code there cannot call internal types of another assembly.
    /// </remarks>
    public sealed class VsUserNotificationProvider
    {
        private readonly ToolWindowNotificationService notifications;

        internal VsUserNotificationProvider(ToolWindowNotificationService service)
        {
            notifications = service ?? throw new ArgumentNullException(nameof(service));
        }

        public Guid Id => notifications.Identity.ProviderId;

        public Task RefreshAsync(uint lcid) => notifications.RefreshAsync(lcid);

        public Task<bool> OnNotificationClickedAsync(Guid notificationId)
            => notifications.OnNotificationClickedAsync(notificationId);

        public Task<bool> OnNotificationDismissedAsync(Guid notificationId)
            => notifications.OnNotificationDismissedAsync(notificationId);

        public Task<bool> OnNotificationExpiredAsync(Guid notificationId)
            => notifications.OnNotificationExpiredAsync(notificationId);
    }

    /// <summary>
    /// Creates the object that the extension registers as its notification provider service:
    /// an implementation of the internal IVsUserNotificationProvider, emitted at runtime since
    /// the interface is not in a reference assembly, that forwards to a
    /// <see cref="VsUserNotificationProvider"/>.
    /// </summary>
    internal static class VsUserNotificationProviderAdapterFactory
    {
        private const string UserNotificationsAssemblyName =
            "Microsoft.Internal.VisualStudio.UserNotifications";

        private const string ProviderInterfaceName =
            UserNotificationsAssemblyName + ".Internal.IVsUserNotificationProvider";

        private const string NotificationInterfaceName =
            UserNotificationsAssemblyName + ".Internal.IVsUserNotification";

        private static readonly Lazy<Type?> AdapterType = new Lazy<Type?>(CreateAdapterType);

        public static object Create(VsUserNotificationProvider provider, IExtensionLog log)
        {
            var type = AdapterType.Value;
            if (type == null) {
                log.Warning("Notifications: the notification provider adapter could not be "
                    + "created because the required runtime interfaces were not found.");
                throw new InvalidOperationException(
                    "Required Visual Studio user notification runtime interfaces were not "
                    + "found.");
            }

            if (Activator.CreateInstance(type, provider) is { } adapter)
                return adapter;

            throw new InvalidOperationException(
                "Visual Studio user notification provider adapter could not be created.");
        }

        private static Type? CreateAdapterType()
        {
            var providerInterface = GetRuntimeType(ProviderInterfaceName);
            var notificationInterface = GetRuntimeType(NotificationInterfaceName);
            if (providerInterface == null || notificationInterface == null)
                return null;

            // One dynamic assembly per extension, each named after the extension assembly.
            var extensionName = typeof(VsUserNotificationProvider).Assembly.GetName().Name;
            var assemblyName = new AssemblyName(extensionName + ".UserNotificationProviderAdapter");
            var assemblyBuilder = AssemblyBuilder.DefineDynamicAssembly(assemblyName,
                AssemblyBuilderAccess.Run);
            var moduleBuilder = assemblyBuilder.DefineDynamicModule(assemblyName.Name!);
            var typeBuilder = moduleBuilder.DefineType(
                assemblyName.Name + ".UserNotificationProviderAdapter",
                TypeAttributes.Public | TypeAttributes.Sealed | TypeAttributes.Class);
            typeBuilder.AddInterfaceImplementation(providerInterface);

            var providerField = typeBuilder.DefineField("provider",
                typeof(VsUserNotificationProvider),
                FieldAttributes.Private | FieldAttributes.InitOnly);

            DefineConstructor(typeBuilder, providerField);
            DefineIdGetter(typeBuilder, providerInterface, providerField);
            DefineNotificationMethod(typeBuilder, providerInterface, notificationInterface,
                providerField, "OnClickAsync",
                nameof(VsUserNotificationProvider.OnNotificationClickedAsync));
            DefineNotificationMethod(typeBuilder, providerInterface, notificationInterface,
                providerField, "OnDismissAsync",
                nameof(VsUserNotificationProvider.OnNotificationDismissedAsync));
            DefineNotificationMethod(typeBuilder, providerInterface, notificationInterface,
                providerField, "OnExpireAsync",
                nameof(VsUserNotificationProvider.OnNotificationExpiredAsync));
            DefineRefreshMethod(typeBuilder, providerInterface, providerField);

            return typeBuilder.CreateType();
        }

        private static Type? GetRuntimeType(string name)
        {
            var type = AppDomain.CurrentDomain
                .GetAssemblies()
                .FirstOrDefault(assembly => string.Equals(assembly.GetName().Name,
                    UserNotificationsAssemblyName, StringComparison.Ordinal))
                ?.GetType(name, throwOnError: false);
            return type ?? Type.GetType(name + ", " + UserNotificationsAssemblyName,
                throwOnError: false);
        }

        private static void DefineConstructor(TypeBuilder typeBuilder, FieldInfo providerField)
        {
            var constructor = typeBuilder.DefineConstructor(MethodAttributes.Public,
                CallingConventions.Standard, new[] { typeof(VsUserNotificationProvider) });
            var il = constructor.GetILGenerator();
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Call, typeof(object).GetConstructor(Type.EmptyTypes)!);
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldarg_1);
            il.Emit(OpCodes.Stfld, providerField);
            il.Emit(OpCodes.Ret);
        }

        private static void DefineIdGetter(TypeBuilder typeBuilder, Type providerInterface,
            FieldInfo providerField)
        {
            var interfaceMethod = providerInterface.GetProperty("ID")?.GetMethod
                ?? throw new MissingMethodException(providerInterface.FullName, "get_ID");
            var method = typeBuilder.DefineMethod(interfaceMethod.Name,
                MethodAttributes.Public | MethodAttributes.Virtual | MethodAttributes.Final
                    | MethodAttributes.HideBySig | MethodAttributes.SpecialName,
                typeof(Guid), Type.EmptyTypes);
            var il = method.GetILGenerator();
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldfld, providerField);
            il.Emit(OpCodes.Callvirt, typeof(VsUserNotificationProvider)
                .GetProperty(nameof(VsUserNotificationProvider.Id))!.GetMethod!);
            il.Emit(OpCodes.Ret);
            typeBuilder.DefineMethodOverride(method, interfaceMethod);
        }

        private static void DefineNotificationMethod(TypeBuilder typeBuilder,
            Type providerInterface, Type notificationInterface, FieldInfo providerField,
            string interfaceMethodName, string providerMethodName)
        {
            var interfaceMethod = providerInterface.GetMethod(interfaceMethodName)
                ?? throw new MissingMethodException(providerInterface.FullName,
                    interfaceMethodName);
            var identifierGetter = notificationInterface.GetProperty("Identifier")?.GetMethod
                ?? throw new MissingMethodException(notificationInterface.FullName,
                    "get_Identifier");
            var providerMethod = typeof(VsUserNotificationProvider).GetMethod(providerMethodName)
                ?? throw new MissingMethodException(typeof(VsUserNotificationProvider).FullName,
                    providerMethodName);

            var method = typeBuilder.DefineMethod(interfaceMethod.Name,
                MethodAttributes.Public | MethodAttributes.Virtual | MethodAttributes.Final
                    | MethodAttributes.HideBySig,
                typeof(Task<bool>), new[] { notificationInterface });
            var il = method.GetILGenerator();
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldfld, providerField);
            il.Emit(OpCodes.Ldarg_1);
            il.Emit(OpCodes.Callvirt, identifierGetter);
            il.Emit(OpCodes.Callvirt, providerMethod);
            il.Emit(OpCodes.Ret);
            typeBuilder.DefineMethodOverride(method, interfaceMethod);
        }

        private static void DefineRefreshMethod(TypeBuilder typeBuilder, Type providerInterface,
            FieldInfo providerField)
        {
            var interfaceMethod = providerInterface.GetMethod("RefreshAsync")
                ?? throw new MissingMethodException(providerInterface.FullName, "RefreshAsync");
            var providerMethod = typeof(VsUserNotificationProvider)
                .GetMethod(nameof(VsUserNotificationProvider.RefreshAsync))
                ?? throw new MissingMethodException(typeof(VsUserNotificationProvider).FullName,
                    nameof(VsUserNotificationProvider.RefreshAsync));

            var method = typeBuilder.DefineMethod(interfaceMethod.Name,
                MethodAttributes.Public | MethodAttributes.Virtual | MethodAttributes.Final
                    | MethodAttributes.HideBySig,
                typeof(Task), new[] { typeof(uint) });
            var il = method.GetILGenerator();
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldfld, providerField);
            il.Emit(OpCodes.Ldarg_1);
            il.Emit(OpCodes.Callvirt, providerMethod);
            il.Emit(OpCodes.Ret);
            typeBuilder.DefineMethodOverride(method, interfaceMethod);
        }
    }

    /// <summary>
    /// The internal service of Visual Studio that hands out the notification manager.
    /// </summary>
    [Guid("153FA24E-5B64-4447-964E-FF57B2491A43")]
    internal sealed class SVsUserNotificationServiceInternalInterop
    {
    }
}
