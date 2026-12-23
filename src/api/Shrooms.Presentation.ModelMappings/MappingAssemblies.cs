using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace Shrooms.Presentation.ModelMappings
{
    /// <summary>
    /// The assemblies that hold mapping configuration, the Mapster registers (<c>IRegister</c>). MapsterConfiguration, which
    /// IocBootstrapper registers and the mapping tests build, scans this list.
    /// </summary>
    public static class MappingAssemblies
    {
        public static IReadOnlyList<string> Names { get; } = Array.AsReadOnly(new[] { "Shrooms.Presentation.ModelMappings", "Shrooms.Premium" });

        public static Assembly[] Load()
        {
            return Names.Select(Assembly.Load).ToArray();
        }
    }
}
