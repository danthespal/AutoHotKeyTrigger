namespace OriathHub.Plugins.AutoHotKeyTrigger
{
    using System;
    using Newtonsoft.Json.Serialization;

    /// <summary>
    ///     Restricts <c>TypeNameHandling</c> deserialization to types defined by this plugin.
    ///     <para>
    ///     The saved profile format is polymorphic (rules hold <c>IComponent</c> implementations chosen
    ///     at runtime), so <c>TypeNameHandling.Auto</c> is required to round-trip it. Left unrestricted,
    ///     that lets a <c>$type</c> in settings.txt name <em>any</em> type the process can load and have
    ///     Newtonsoft construct and populate it — the standard .NET deserialization gadget surface. The
    ///     file is user-local rather than attacker-supplied, but profiles get shared between players,
    ///     so the allow-list costs nothing and closes the hole.
    ///     </para>
    /// </summary>
    internal sealed class PluginTypeBinder : ISerializationBinder
    {
        private static readonly string PluginAssemblyName =
            typeof(PluginTypeBinder).Assembly.GetName().Name ?? string.Empty;

        /// <summary>Shared instance; the binder is stateless.</summary>
        internal static readonly PluginTypeBinder Instance = new();

        /// <inheritdoc/>
        public Type BindToType(string? assemblyName, string typeName)
        {
            // Resolve strictly against this plugin's own assembly. A $type naming anything else (the
            // BCL, the host, another plugin) never reaches Type.GetType and simply fails to bind.
            var resolved = typeof(PluginTypeBinder).Assembly.GetType(typeName, throwOnError: false);
            if (resolved == null)
            {
                throw new System.Runtime.Serialization.SerializationException(
                    $"Refusing to deserialize '{typeName}': only types from {PluginAssemblyName} are allowed.");
            }

            return resolved;
        }

        /// <inheritdoc/>
        public void BindToName(Type serializedType, out string? assemblyName, out string? typeName)
        {
            // Deliberately identical to Newtonsoft's default output, so files written with this binder
            // stay readable by a build without it. Only the read side is restricted.
            assemblyName = serializedType.Assembly.FullName;
            typeName = serializedType.FullName;
        }
    }
}
