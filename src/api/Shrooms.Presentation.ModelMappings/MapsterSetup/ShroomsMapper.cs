using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using Mapster;
using MapsterMapper;

namespace Shrooms.Presentation.ModelMappings.MapsterSetup
{
    /// <summary>
    /// The application's IMapper: Mapster's, plus AutoMapper's handling of a null source at the root of a call, which the
    /// call sites were written against. Members inside a map are MapsterSettings' business; this is only about what is
    /// passed to Map itself. Pinned against AutoMapper by ShroomsMapperTests.
    /// <list type="bullet">
    /// <item>A null source mapped to a collection type gives an empty collection, not null, so an endpoint still answers []:
    /// an empty List for an interface such as IEnumerable, an empty array for an array, a new instance of a concrete type.</item>
    /// <item>A null source mapped onto an existing destination returns that destination, untouched, rather than null.</item>
    /// </list>
    /// </summary>
    public class ShroomsMapper : Mapper
    {
        // Null where the type is no collection, or one with no empty instance to build; those keep Mapster's null.
        private static readonly ConcurrentDictionary<Type, Func<object>> EmptyCollections = new();

        public ShroomsMapper(TypeAdapterConfig config)
            : base(config)
        {
        }

        public override TDestination Map<TDestination>(object source)
        {
            return source == null ? EmptyCollectionOrDefault<TDestination>() : base.Map<TDestination>(source);
        }

        public override TDestination Map<TSource, TDestination>(TSource source)
        {
            return source == null ? EmptyCollectionOrDefault<TDestination>() : base.Map<TSource, TDestination>(source);
        }

        public override TDestination Map<TSource, TDestination>(TSource source, TDestination destination)
        {
            return source == null ? destination : base.Map(source, destination);
        }

        public override object Map(object source, object destination, Type sourceType, Type destinationType)
        {
            return source == null ? destination : base.Map(source, destination, sourceType, destinationType);
        }

        private static TDestination EmptyCollectionOrDefault<TDestination>()
        {
            var create = EmptyCollections.GetOrAdd(typeof(TDestination), EmptyCollectionFactory);
            return create == null ? default : (TDestination)create();
        }

        private static Func<object> EmptyCollectionFactory(Type type)
        {
            if (type == typeof(string) || !typeof(IEnumerable).IsAssignableFrom(type))
            {
                return null;
            }

            if (type.IsArray)
            {
                var elementType = type.GetElementType();
                return () => Array.CreateInstance(elementType, 0);
            }

            var concrete = type.IsInterface ? Implementation(type) : type;
            if (concrete == null || concrete.IsAbstract || concrete.GetConstructor(Type.EmptyTypes) == null || !type.IsAssignableFrom(concrete))
            {
                return null;
            }

            return () => Activator.CreateInstance(concrete);
        }

        // The class AutoMapper builds for a collection interface.
        private static Type Implementation(Type collectionInterface)
        {
            if (!collectionInterface.IsGenericType)
            {
                return typeof(List<object>);
            }

            var definition = collectionInterface.GetGenericTypeDefinition();
            var arguments = collectionInterface.GetGenericArguments();
            if (definition == typeof(IDictionary<,>) || definition == typeof(IReadOnlyDictionary<,>))
            {
                return typeof(Dictionary<,>).MakeGenericType(arguments);
            }

            if (definition == typeof(ISet<>) || definition == typeof(IReadOnlySet<>))
            {
                return typeof(HashSet<>).MakeGenericType(arguments);
            }

            return arguments.Length == 1 ? typeof(List<>).MakeGenericType(arguments) : null;
        }
    }
}
