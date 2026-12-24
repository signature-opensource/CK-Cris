using CK.Core;
using CK.Cris;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;

namespace CK.Setup.Cris;

/// <summary>
/// The description of the commands and the events of an App, for the tools: a product of the App that the engines
/// complete (CK.Cris.AspNet.Engine sets the <c>"Route"</c> of the commands), then the Cris engine adds it to the
/// <see cref="AppDescription"/> as its <c>"Cris"</c> section.
/// <para>
/// A command: its name, its kind, its exposure, its target (<c>"Party"</c> for a party command, <c>"EndpointOnly"</c> for
/// a command that never leaves its receiving endpoint, absent for a singleton command), its result type, whether it
/// carries sensitive data, its ambient values,
/// its handler (its owner class and its method; null when the App doesn't handle it), its incoming and handling
/// validators, its ambient service configurators and restorers, its post handlers. An event: its name, its kind, its
/// exposure, whether it carries sensitive data, its handlers. A handler is its owner class with its assembly, its method
/// name and the type of its command, event or part parameter (it identifies an overload), never a file or a line: a tool
/// reads them from the attribute of the method. Ordered by name.
/// </para>
/// </summary>
public sealed class CrisDescription
{
    readonly List<(CrisType Type, JsonObject Json)> _items;
    readonly Dictionary<CrisType, JsonObject> _index;

    internal CrisDescription( CrisTypeRegistry registry )
    {
        _items = registry.CrisTypes.OrderBy( t => t.PocoName, StringComparer.Ordinal )
                                   .Select( t => (t, Describe( registry, t )) )
                                   .ToList();
        _index = _items.ToDictionary( i => i.Type, i => i.Json );
    }

    /// <summary>
    /// Gets the JSON description of a command or an event of the App: a contributor completes it.
    /// </summary>
    /// <param name="crisType">The command or the event.</param>
    /// <returns>Its description.</returns>
    public JsonObject Get( CrisType crisType ) => _index[crisType];

    static bool IsCommand( CrisType t ) => t.Kind is CrisPocoKind.Command or CrisPocoKind.CommandWithResult;

    static JsonObject Describe( CrisTypeRegistry registry, CrisType t )
    {
        var o = new JsonObject
        {
            ["Name"] = t.PocoName,
            ["Kind"] = t.Kind.ToString(),
            ["Exposure"] = t.Exposure.ToString()
        };
        if( IsCommand( t ) )
        {
            if( typeof( ICommandTargetParty ).IsAssignableFrom( t.CrisPocoType.Type ) ) o["Target"] = "Party";
            else if( typeof( ICommandEndpointOnly ).IsAssignableFrom( t.CrisPocoType.Type ) ) o["Target"] = "EndpointOnly";
        }
        if( t.CommandResultType != null ) o["Result"] = t.CommandResultType.CSharpName;
        o["Sensitive"] = registry.Sensitive?.HasSensitiveData( t ) ?? false;
        if( IsCommand( t ) )
        {
            o["AmbientValues"] = Strings( t.AmbientValueFields.Select( f => f.Name ) );
            o["Handler"] = t.CommandHandler != null ? Handler( t.CommandHandler ) : null;
            o["IncomingValidators"] = Handlers( t.IncomingValidators );
            o["HandlingValidators"] = Handlers( t.HandlingValidators );
            o["Configurators"] = Handlers( t.AmbientServicesConfigurators );
            o["Restorers"] = Handlers( t.AmbientServicesRestorers );
            o["PostHandlers"] = Handlers( t.PostHandlers );
        }
        else
        {
            o["Handlers"] = Handlers( t.EventHandlers );
        }
        return o;

        static JsonArray Handlers( IEnumerable<HandlerBase> handlers ) => new JsonArray( handlers.Select( h => (JsonNode?)Handler( h ) ).ToArray() );

        static JsonArray Strings( IEnumerable<string> values ) => new JsonArray( values.Select( v => (JsonNode?)JsonValue.Create( v ) ).ToArray() );
    }

    static JsonObject Handler( HandlerBase h )
    {
        var parameter = h switch
        {
            HandlerMethod m => m.CommandParameter,
            HandlerMultiTargetMethod m => m.ThisPocoParameter,
            HandlerPostMethod m => m.CmdOrPartParameter,
            HandlerLocalEventMethod m => m.EventOrPartParameter,
            _ => Throw.NotSupportedException<System.Reflection.ParameterInfo>( h.Kind.ToString() )
        };
        return new JsonObject
        {
            ["Type"] = h.Owner.ClassType.ToCSharpName(),
            ["Method"] = h.Method.Name,
            ["Assembly"] = h.Owner.ClassType.Assembly.GetName().Name,
            ["Parameter"] = parameter.ParameterType.ToCSharpName()
        };
    }

    static string Name( JsonNode handler ) => $"{(string?)handler["Type"]}.{(string?)handler["Method"]}";

    internal JsonObject ToJson()
    {
        return new JsonObject
        {
            ["Commands"] = new JsonArray( _items.Where( i => IsCommand( i.Type ) ).Select( i => (JsonNode?)i.Json.DeepClone() ).ToArray() ),
            ["Events"] = new JsonArray( _items.Where( i => !IsCommand( i.Type ) ).Select( i => (JsonNode?)i.Json.DeepClone() ).ToArray() )
        };
    }

    // From the JSON: what the contributors added (the route) is in it.
    internal string ToMarkdown()
    {
        var nl = Environment.NewLine;
        var b = new StringBuilder();
        var commands = _items.Where( i => IsCommand( i.Type ) ).Select( i => i.Json ).ToList();
        var events = _items.Where( i => !IsCommand( i.Type ) ).Select( i => i.Json ).ToList();
        b.Append( "### The commands" ).Append( nl ).Append( nl );
        if( commands.Count == 0 )
        {
            b.Append( "*(none)*" ).Append( nl ).Append( nl );
        }
        else
        {
            bool withRoute = commands.Any( c => c["Route"] != null );
            b.Append( "| Command | Exposure | Handler |" ).Append( withRoute ? " Route |" : "" ).Append( nl )
             .Append( "|---|---|---|" ).Append( withRoute ? "---|" : "" ).Append( nl );
            foreach( var c in commands )
            {
                var h = c["Handler"];
                b.Append( "| `" ).Append( (string?)c["Name"] ).Append( "` | " ).Append( (string?)c["Exposure"] ).Append( " | " )
                 .Append( h != null ? $"`{Name( h )}`" : "*not handled*" ).Append( " |" );
                if( withRoute ) b.Append( ' ' ).Append( c["Route"] is JsonNode r ? $"`{(string?)r}`" : "" ).Append( " |" );
                b.Append( nl );
            }
            b.Append( nl );
        }
        b.Append( "### The events" ).Append( nl ).Append( nl );
        if( events.Count == 0 )
        {
            b.Append( "*(none)*" ).Append( nl );
        }
        else
        {
            b.Append( "| Event | Exposure | Handlers |" ).Append( nl ).Append( "|---|---|---|" ).Append( nl );
            foreach( var e in events )
            {
                var handlers = e["Handlers"]!.AsArray().Select( n => $"`{Name( n! )}`" ).ToList();
                b.Append( "| `" ).Append( (string?)e["Name"] ).Append( "` | " ).Append( (string?)e["Exposure"] ).Append( " | " )
                 .Append( handlers.Count == 0 ? "*none*" : string.Join( ", ", handlers ) ).Append( " |" ).Append( nl );
            }
        }
        return b.ToString();
    }
}
