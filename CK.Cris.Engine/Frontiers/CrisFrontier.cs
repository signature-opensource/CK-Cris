using CK.Core;
using Microsoft.Extensions.Configuration;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace CK.Setup.Cris;

/// <summary>
/// The kind of a <see cref="CrisFrontierEntry"/>.
/// </summary>
public enum CrisFrontierEntryKind
{
    /// <summary>
    /// A name: "AllExchangeable", "None" or a named frontier (see <see cref="CrisFrontiers"/>).
    /// </summary>
    Name,

    /// <summary>
    /// An assembly qualified type name: <c>"Namespace.IMyCommand, Assembly"</c>.
    /// </summary>
    Type,

    /// <summary>
    /// The glob of an assembly: <c>"*, Assembly"</c>, its exchangeable Poco types but the private commands and events.
    /// </summary>
    Glob
}

/// <summary>
/// An entry of a <see cref="CrisFrontier"/>.
/// </summary>
/// <param name="Kind">The kind of the entry.</param>
/// <param name="Text">The entry as written (trimmed).</param>
/// <param name="TypeName">The full name of the type of a <see cref="CrisFrontierEntryKind.Type"/> entry, null otherwise.</param>
/// <param name="AssemblyName">The assembly of a <see cref="CrisFrontierEntryKind.Type"/> or a <see cref="CrisFrontierEntryKind.Glob"/> entry, null for a name.</param>
public sealed record CrisFrontierEntry( CrisFrontierEntryKind Kind, string Text, string? TypeName, string? AssemblyName )
{
    /// <summary>
    /// Returns the <see cref="Text"/>.
    /// </summary>
    /// <returns>The entry as written.</returns>
    public override string ToString() => Text;
}

/// <summary>
/// A frontier value, parsed: <c>string|string[]|{ "Types", "ExcludedTypes" }</c> (see <see cref="CrisConfiguration.Frontiers"/>).
/// A string is one entry, a list is a union, <c>"ExcludedTypes"</c> removes its entries from the union of the
/// <c>"Types"</c>. An entry without a comma is a name, an entry with a comma is an assembly qualified type name or the
/// glob of an assembly (<c>"*, Assembly"</c>).
/// <para>
/// This is the syntax only: the names are checked by <see cref="CrisFrontiers.CheckNames"/>, the types by the engine
/// (<see cref="CrisFrontierCompiler"/>: they need the Poco type system of the App).
/// </para>
/// </summary>
public sealed class CrisFrontier
{
    CrisFrontier( string path, IReadOnlyList<CrisFrontierEntry> types, IReadOnlyList<CrisFrontierEntry> excludedTypes )
    {
        Path = path;
        Types = types;
        ExcludedTypes = excludedTypes;
    }

    /// <summary>
    /// Gets the configuration path of the value.
    /// </summary>
    public string Path { get; }

    /// <summary>
    /// Gets the entries whose union is the frontier (before its <see cref="ExcludedTypes"/>).
    /// </summary>
    public IReadOnlyList<CrisFrontierEntry> Types { get; }

    /// <summary>
    /// Gets the entries removed from the union of the <see cref="Types"/> (with the types that require them).
    /// </summary>
    public IReadOnlyList<CrisFrontierEntry> ExcludedTypes { get; }

    /// <summary>
    /// Gets the name when the frontier is a single name (its simplest form, the only one that a burnt value has), null
    /// otherwise.
    /// </summary>
    public string? Name => ExcludedTypes.Count == 0 && Types.Count == 1 && Types[0].Kind == CrisFrontierEntryKind.Name ? Types[0].Text : null;

    /// <summary>
    /// Gets the names that the frontier references (in its <see cref="Types"/> and its <see cref="ExcludedTypes"/>).
    /// </summary>
    public IEnumerable<string> ReferencedNames => Types.Concat( ExcludedTypes ).Where( e => e.Kind == CrisFrontierEntryKind.Name ).Select( e => e.Text );

    /// <summary>
    /// Parses a frontier value.
    /// </summary>
    /// <param name="monitor">The monitor that receives the errors.</param>
    /// <param name="value">The section of the value.</param>
    /// <returns>The frontier, null on error.</returns>
    public static CrisFrontier? TryParse( IActivityMonitor monitor, IConfigurationSection value )
    {
        Throw.CheckNotNullArgument( monitor );
        Throw.CheckNotNullArgument( value );
        var types = new List<CrisFrontierEntry>();
        var excluded = new List<CrisFrontierEntry>();
        bool success = true;
        var children = value.GetChildren().ToList();
        if( children.Count == 0 || IsList( children ) )
        {
            success = ReadEntries( monitor, value, types );
        }
        else
        {
            bool hasTypes = false;
            foreach( var c in children )
            {
                if( c.Key.Equals( "Types", StringComparison.OrdinalIgnoreCase ) )
                {
                    hasTypes = true;
                    success &= ReadEntries( monitor, c, types );
                }
                else if( c.Key.Equals( "ExcludedTypes", StringComparison.OrdinalIgnoreCase ) )
                {
                    success &= ReadEntries( monitor, c, excluded );
                }
                else
                {
                    monitor.Error( $"Unknown key '{c.Path}': a frontier is a string, a list of strings, or an object with \"Types\" and \"ExcludedTypes\"." );
                    success = false;
                }
            }
            if( !hasTypes )
            {
                monitor.Error( $"The frontier '{value.Path}' has no \"Types\": its \"ExcludedTypes\" are removed from the union of its \"Types\"." );
                success = false;
            }
        }
        return success ? new CrisFrontier( value.Path, types, excluded ) : null;
    }

    /// <summary>
    /// Parses an entry of a frontier: a name, an assembly qualified type name (only its assembly name is kept: a version
    /// or a culture after it is ignored), or the glob of an assembly.
    /// </summary>
    /// <param name="text">The entry.</param>
    /// <param name="error">The reason why the entry is invalid.</param>
    /// <returns>The entry, null when it is invalid.</returns>
    public static CrisFrontierEntry? TryParseEntry( string text, out string? error )
    {
        error = null;
        text = text.Trim();
        int comma = text.IndexOf( ',' );
        if( comma < 0 )
        {
            if( text.Length == 0 || text.Any( c => char.IsWhiteSpace( c ) || c == ':' || c == '*' ) )
            {
                error = $"'{text}' is not a valid name: a name has no white space, no ':' and no '*'; a type is written with its assembly (\"Namespace.IMyCommand, Assembly\"), the glob of an assembly is \"*, Assembly\".";
                return null;
            }
            return new CrisFrontierEntry( CrisFrontierEntryKind.Name, text, null, null );
        }
        var typeName = text[..comma].Trim();
        var assembly = text[(comma + 1)..];
        int next = assembly.IndexOf( ',' );
        if( next >= 0 ) assembly = assembly[..next];
        assembly = assembly.Trim();
        if( typeName.Length == 0 || assembly.Length == 0 )
        {
            error = $"'{text}' is not a valid entry: a type is written with its assembly (\"Namespace.IMyCommand, Assembly\"), the glob of an assembly is \"*, Assembly\".";
            return null;
        }
        if( typeName == "*" ) return new CrisFrontierEntry( CrisFrontierEntryKind.Glob, text, null, assembly );
        if( typeName.Contains( '*' ) )
        {
            error = $"'{text}' is not a valid entry: the only glob is \"*, Assembly\" (the Poco types of an assembly).";
            return null;
        }
        return new CrisFrontierEntry( CrisFrontierEntryKind.Type, text, typeName, assembly );
    }

    // A section whose children are a list (the .NET configuration represents a JSON array by the keys "0", "1"...).
    static bool IsList( List<IConfigurationSection> children )
        => children.All( c => int.TryParse( c.Key, NumberStyles.None, CultureInfo.InvariantCulture, out _ ) );

    // A string or a list of strings.
    static bool ReadEntries( IActivityMonitor monitor, IConfigurationSection s, List<CrisFrontierEntry> entries )
    {
        var children = s.GetChildren().ToList();
        if( children.Count == 0 ) return ReadEntry( monitor, s, entries );
        if( !IsList( children ) )
        {
            monitor.Error( $"'{s.Path}' must be a string or a list of strings." );
            return false;
        }
        bool success = true;
        foreach( var c in children )
        {
            if( c.GetChildren().Any() )
            {
                monitor.Error( $"'{c.Path}' must be a string: a frontier entry is a name, a type (\"Namespace.IMyCommand, Assembly\") or the glob of an assembly (\"*, Assembly\")." );
                success = false;
            }
            else success &= ReadEntry( monitor, c, entries );
        }
        return success;
    }

    static bool ReadEntry( IActivityMonitor monitor, IConfigurationSection s, List<CrisFrontierEntry> entries )
    {
        if( string.IsNullOrWhiteSpace( s.Value ) )
        {
            monitor.Error( $"'{s.Path}' is empty: a frontier entry is a name, a type (\"Namespace.IMyCommand, Assembly\") or the glob of an assembly (\"*, Assembly\"). \"None\" lets nothing through." );
            return false;
        }
        var entry = TryParseEntry( s.Value, out var error );
        if( entry == null )
        {
            monitor.Error( $"Invalid '{s.Path}': {error}" );
            return false;
        }
        entries.Add( entry );
        return true;
    }

    /// <summary>
    /// Returns the frontier as it could be written.
    /// </summary>
    /// <returns>A readable string.</returns>
    public override string ToString()
    {
        var types = string.Join( ", ", Types.Select( e => $"\"{e.Text}\"" ) );
        return ExcludedTypes.Count == 0
                ? (Types.Count == 1 ? types : $"[{types}]")
                : $"{{ \"Types\": [{types}], \"ExcludedTypes\": [{string.Join( ", ", ExcludedTypes.Select( e => $"\"{e.Text}\"" ) )}] }}";
    }
}
