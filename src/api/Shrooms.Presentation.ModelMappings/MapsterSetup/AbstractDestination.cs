using System;

namespace Shrooms.Presentation.ModelMappings.MapsterSetup
{
    /// <summary>
    /// For maps whose destination type is abstract. Mapster will not compile such a map, or any map that reaches it through a
    /// member, without ConstructUsing. <c>.ConstructUsing(src =&gt; AbstractDestination.Refuse&lt;T&gt;())</c> keeps what
    /// AutoMapper did: the map compiles, a null source member still maps to null, mapping onto an existing object works, and
    /// creating one throws ArgumentException.
    /// </summary>
    public static class AbstractDestination
    {
        public static T Refuse<T>()
        {
            throw new ArgumentException($"Cannot create an instance of abstract type {typeof(T)}.", "type");
        }
    }
}
