using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Mapster;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Shrooms.DataLayer.EntityModels.Models;

namespace Shrooms.Premium.Tests.ModelMappings
{
    /// <summary>
    /// What the Mapster config does for a pair of types, written down as JSON. Each pair runs on the samples the AutoMapper
    /// parity gate used: a filled one, an empty one (the null branches), the hand-written ones, and for self-referencing maps
    /// a cyclic one. Each non-cyclic sample is mapped onto a new destination and onto a populated existing one, as updates of
    /// tracked entities do; there the snapshot also records which navigations were kept, replaced or cleared.
    /// A case records the result, or what the mapping throws.
    /// </summary>
    public static class MappingSnapshots
    {
        private const string ExistingSalt = "existing-";

        // Members computed from today's date. Two runs in a row agree on them, so they would not show as noise, but the
        // snapshot would stop matching once the date moves on.
        private static readonly HashSet<string> ClockMembers = new() { nameof(ApplicationUser.YearsEmployed) };

        private static readonly JsonSerializerSettings ReadSettings = new() { DateParseHandling = DateParseHandling.None, FloatParseHandling = FloatParseHandling.Decimal };

        /// <summary>The snapshot files in the source tree, where Regenerate writes them.</summary>
        public static string SourceDirectory([CallerFilePath] string thisFile = "")
        {
            return Path.Combine(Path.GetDirectoryName(thisFile)!, "Snapshots");
        }

        /// <summary>The snapshot files copied next to the test assembly, which the tests read.</summary>
        public static string OutputDirectory(string testDirectory)
        {
            return Path.Combine(testDirectory, "ModelMappings", "Snapshots");
        }

        public static string FileName(Type source, Type destination)
        {
            var name = MappingSamples.Name(source, destination).Replace(" → ", "__").Replace('<', '[').Replace('>', ']').Replace(", ", ",");
            return name + ".json";
        }

        public static JObject Read(string path)
        {
            return JsonConvert.DeserializeObject<JObject>(File.ReadAllText(path), ReadSettings);
        }

        public static void Write(string path, JObject snapshot)
        {
            File.WriteAllText(path, snapshot.ToString(Formatting.Indented).Replace("\r\n", "\n") + "\n");
        }

        public static (Type Source, Type Destination) Pair(JObject snapshot)
        {
            return (Resolve((string)snapshot["source"]), Resolve((string)snapshot["destination"]));
        }

        // The pairs registered by name (NewConfig, ForType). ForSourceType and ForDestinationType register under void for
        // the open side, so they are not pairs.
        public static IEnumerable<(Type Source, Type Destination)> RegisteredPairs(TypeAdapterConfig config)
        {
            return config.RuleMap.Keys
                .Where(k => k.Source != typeof(void) && k.Destination != typeof(void))
                .Select(k => (k.Source, k.Destination));
        }

        /// <summary>
        /// Maps every sample of the pair with the mapper (built over config) and writes down what came out. Two snapshots of
        /// the same mapping are equal: values that differ between two runs, such as a new Guid or DateTime.Now from the
        /// destination's constructor, are blanked and their paths listed under "noise".
        /// </summary>
        public static JObject Take(MapsterMapper.IMapper mapper, TypeAdapterConfig config, Type source, Type destination)
        {
            var cases = new JObject();
            var ontoTypes = OntoTypes(destination);
            foreach (var (label, sample) in Samples(config, source, destination))
            {
                cases.Add(label, Run(() => mapper.Map(sample(), source, destination), null));
                if (label == "cyclic")
                {
                    continue;
                }

                foreach (var ontoType in ontoTypes)
                {
                    var key = ontoType == destination ? $"{label} onto an existing one" : $"{label} onto an existing {ontoType.Name}";
                    cases.Add(key, Run(() => mapper.Map(sample(), source, destination), existing => mapper.Map(sample(), existing, source, destination), ontoType));
                }
            }

            var snapshot = new JObject { ["source"] = Key(source), ["destination"] = Key(destination), ["cases"] = cases };
            return Normalize(snapshot);
        }

        // Leaf paths where the two snapshots differ, as "cases['generated'].result.Floor.Name".
        public static List<string> Differences(JObject expected, JObject actual)
        {
            return MappingSamples.DifferingPaths(expected, actual);
        }

        // The samples of a pair, by label. Hand-written ones come from HandWrittenSamples; a self-referencing map whose
        // hand-written samples hold no cycle gets the filled sample with its back-references closed.
        private static List<(string Label, Func<object> Sample)> Samples(TypeAdapterConfig config, Type source, Type destination)
        {
            var samples = new List<(string, Func<object>)>();
            if (MappingSamples.Fill(source) != null)
            {
                samples.Add(("generated", () => MappingSamples.Fill(source)));
            }

            if (MappingSamples.Empty(source) != null)
            {
                samples.Add(("empty", () => MappingSamples.Empty(source)));
            }

            var handWritten = HandWrittenSamples.All.TryGetValue((source, destination), out var found) ? found : Array.Empty<Func<object>>();
            samples.AddRange(handWritten.Select((sample, i) => (handWritten.Length == 1 ? "hand-written" : $"hand-written {i + 1}", sample)));

            if (PreservesReferences(config, source, destination) && !handWritten.Any(sample => MappingSamples.HasCycle(sample())))
            {
                object Cyclic()
                {
                    var sample = MappingSamples.Fill(source);
                    return sample != null && MappingSamples.CloseCycles(sample, source) > 0 ? sample : null;
                }

                if (Cyclic() != null)
                {
                    samples.Add(("cyclic", Cyclic));
                }
            }

            return samples;
        }

        // What an update maps onto: the destination itself, or for an abstract destination each concrete class in its
        // assembly, the classes it can be at run time. Strings, collections and types no sample can be built for are left out.
        private static IReadOnlyList<Type> OntoTypes(Type destination)
        {
            if (destination == typeof(string) || typeof(IEnumerable).IsAssignableFrom(destination) || !destination.IsClass)
            {
                return Array.Empty<Type>();
            }

            if (!destination.IsAbstract)
            {
                return MappingSamples.Fill(destination, ExistingSalt) != null ? new[] { destination } : Array.Empty<Type>();
            }

            Type[] types;
            try
            {
                types = destination.Assembly.GetTypes();
            }
            catch (ReflectionTypeLoadException ex)
            {
                types = ex.Types.Where(t => t != null).ToArray();
            }

            return types
                .Where(t => t.IsClass && !t.IsAbstract && destination.IsAssignableFrom(t) && MappingSamples.Fill(t, ExistingSalt) != null)
                .OrderBy(t => t.FullName, StringComparer.Ordinal)
                .ToList();
        }

        // One case. With ontoType, each run maps onto a fresh populated object of that type, and the navigations of the first
        // run are recorded.
        private static JObject Run(Func<object> mapNew, Func<object, object> mapOnto, Type ontoType = null)
        {
            Dictionary<string, string> navigations = null;
            object Map()
            {
                if (ontoType == null)
                {
                    return mapNew();
                }

                var existing = MappingSamples.Fill(ontoType, ExistingSalt);
                var before = Navigations(existing).ToDictionary(p => p.Name, p => (Value: Get(p, existing), Items: (Get(p, existing) as IEnumerable)?.Cast<object>().ToList()));
                var result = mapOnto(existing);
                navigations ??= result == null
                    ? new Dictionary<string, string>()
                    : Navigations(existing).ToDictionary(p => p.Name, p => State(before[p.Name].Value, before[p.Name].Items, Get(p, result)));
                return result;
            }

            object first;
            try
            {
                first = Map();
            }
            catch (Exception ex)
            {
                var exception = ex.GetBaseException();
                // A Guid in the message comes from a constructor (ApplicationUser's Id), so it differs on every run.
                var message = Regex.Replace(exception.Message.Split('\n')[0].TrimEnd('\r'), "[0-9a-fA-F]{8}-([0-9a-fA-F]{4}-){3}[0-9a-fA-F]{12}", "{guid}");
                return new JObject { ["throws"] = $"{exception.GetType().Name}: {message}" };
            }

            var errors = new List<string>();
            JToken result = Normalize(MappingSamples.ToJson(first, errors));
            var again = Normalize(MappingSamples.ToJson(Map(), new List<string>()));
            var noise = MappingSamples.DifferingPaths(result, again).Union(ClockPaths(result)).ToList();
            if (noise.Contains("(value)"))
            {
                // The result itself differs between runs, as an empty user's new Guid Id mapped to a string does.
                result = JValue.CreateNull();
            }
            else
            {
                MappingSamples.Blank(result, noise);
            }

            var outcome = new JObject { ["result"] = result };
            if (noise.Count > 0)
            {
                outcome["noise"] = new JArray(noise);
            }

            if (errors.Count > 0)
            {
                // A member whose getter throws on the result is left out of it; listed, so that changing shows.
                outcome["unserializable"] = new JArray(errors.Distinct());
            }

            if (navigations?.Count > 0)
            {
                outcome["navigations"] = JObject.FromObject(new SortedDictionary<string, string>(navigations, StringComparer.Ordinal));
            }

            return outcome;
        }

        // Reference-typed members other than strings: the related entities and collections EF tracks.
        private static IEnumerable<PropertyInfo> Navigations(object existing)
        {
            return existing.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Where(p => p.CanRead && p.GetIndexParameters().Length == 0 && !p.PropertyType.IsValueType && p.PropertyType != typeof(string))
                .OrderBy(p => p.Name, StringComparer.Ordinal);
        }

        private static object Get(PropertyInfo property, object target)
        {
            try
            {
                return property.GetValue(target);
            }
            catch (TargetInvocationException)
            {
                return null;
            }
        }

        private static IEnumerable<string> ClockPaths(JToken result)
        {
            return result is JContainer container
                ? container.DescendantsAndSelf().OfType<JProperty>().Where(p => ClockMembers.Contains(p.Name)).Select(p => p.Path)
                : Enumerable.Empty<string>();
        }

        private static string State(object before, List<object> itemsBefore, object after)
        {
            if (before == null)
            {
                return after == null ? "left null" : "set";
            }

            if (!ReferenceEquals(before, after))
            {
                return after == null ? "cleared" : "replaced";
            }

            if (itemsBefore == null)
            {
                return "kept";
            }

            return itemsBefore.SequenceEqual(((IEnumerable)after).Cast<object>()) ? "kept with its items" : "kept, items changed";
        }

        // AutoMapper tracked references on self-referencing maps by itself; in Mapster the maps that need it set it, and
        // only those get a cyclic sample. The setting Mapster ends up with: the highest-priority rule that sets it.
        private static bool PreservesReferences(TypeAdapterConfig config, Type source, Type destination)
        {
            var argument = new PreCompileArgument { SourceType = source, DestinationType = destination, MapType = MapType.Map, ExplicitMapping = true };
            return config.Rules
                .Select(rule => (Rule: rule, Priority: rule.Priority(argument)))
                .Where(r => r.Priority != null)
                .OrderByDescending(r => r.Priority.Value)
                .Select(r => r.Rule.Settings.PreserveReference)
                .FirstOrDefault(p => p != null) == true;
        }

        // Through text, as the file is read: dates stay the strings they are written as (UTC, so the machine's time zone
        // does not show) and numbers keep one form.
        private static T Normalize<T>(T token)
            where T : JToken
        {
            using var text = new StringWriter();
            using (var writer = new JsonTextWriter(text) { DateTimeZoneHandling = DateTimeZoneHandling.Utc })
            {
                token.WriteTo(writer);
            }

            return (T)JsonConvert.DeserializeObject<JToken>(text.ToString(), ReadSettings);
        }

        // The assembly-qualified name without version, culture and key, so a package update does not rename every file.
        private static string Key(Type type)
        {
            return Regex.Replace(type.AssemblyQualifiedName!, @", (Version|Culture|PublicKeyToken)=[^,\]]+", string.Empty);
        }

        private static Type Resolve(string key)
        {
            return Type.GetType(key, name => Assembly.Load(name.Name!), null, throwOnError: true);
        }
    }
}
