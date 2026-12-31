using Mapster;

namespace Shrooms.Presentation.ModelMappings.MapsterSetup
{
    /// <summary>
    /// Global Mapster defaults. They reproduce what AutoMapper did, which the application used until Mapster replaced it, so
    /// the switch changed no API response. Each setting, and each difference from AutoMapper that remains, is pinned by
    /// MapsterSettingsTests.
    /// </summary>
    public static class MapsterSettings
    {
        private static readonly object GlobalSettingsLock = new();
        private static bool _globalSettingsApplied;

        /// <summary>A new config with these defaults. It does not touch <see cref="TypeAdapterConfig.GlobalSettings"/>.</summary>
        public static TypeAdapterConfig Create()
        {
            var config = new TypeAdapterConfig();
            Apply(config);
            return config;
        }

        /// <summary>
        /// Applies these defaults, once, to <see cref="TypeAdapterConfig.GlobalSettings"/>, which the <c>Adapt()</c> extension
        /// methods use, so a stray <c>dto.Adapt&lt;T&gt;()</c> behaves like the injected IMapper. Call it at startup, before
        /// anything maps: a pair Mapster has already compiled keeps the defaults it was compiled with.
        /// </summary>
        public static void ApplyToGlobalSettings()
        {
            lock (GlobalSettingsLock)
            {
                if (_globalSettingsApplied)
                {
                    return;
                }

                Apply(TypeAdapterConfig.GlobalSettings);
                _globalSettingsApplied = true;
            }
        }

        public static void Apply(TypeAdapterConfig config)
        {
            config.Default
                // Member names match case-insensitively ("UserId" fills "UserID"); Mapster's default is exact.
                .NameMatchingStrategy(NameMatchingStrategy.IgnoreCase)
                // A null source collection maps to an empty one; Mapster would return null, turning [] into null in JSON.
                .AddDestinationTransform(DestinationTransform.EmptyCollectionIfNull)
                // Same-type objects are assigned by reference; Mapster would deep-copy them, walking EF navigation graphs.
                // This also shares same-type collections, where AutoMapper built a new collection holding the same elements:
                // harmless unless a caller mutates the result, and the call sites were reviewed for that.
                .ShallowCopyForSameType(true)
                // Inlined nested mappings bypass PreserveReference: without this, Room -> Floor -> Rooms -> Room is not
                // recognised as a cycle and Mapster copies it until MaxDepth (or the stack) runs out.
                .AvoidInlineMapping(true);

            // Not global: PreserveReference. The maps of self-referencing types set it (AutoMapper turned it on for them by
            // itself). A global switch would cost every other mapping.

            // Not global: MaxDepth. Mapster applies it at compile time by unrolling nested mappings to that depth, so the
            // generated code grows exponentially with the number of recursive members: on a type with three, depth 8 takes
            // seconds to compile and depth 10 fails with InvalidProgramException. It also cuts deeper data off silently,
            // where the application expects all of it. Cycles are handled by PreserveReference on the maps that need it instead.
        }
    }
}
