using CK.Core;
using CK.Cris;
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
/// A frontier, parsed (its model is <see cref="CrisFrontierConfiguration"/>): the union of its <see cref="Types"/> minus
/// its <see cref="ExcludedTypes"/>. An entry without a comma is a name, an entry with a comma is an assembly qualified
/// type name or the glob of an assembly (<c>"*, Assembly"</c>).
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
    /// Gets the name when the frontier is a single name (<c>{ "Types": [ "AllExchangeable" ] }</c>), null otherwise.
    /// </summary>
    public string? Name => ExcludedTypes.Count == 0 && Types.Count == 1 && Types[0].Kind == CrisFrontierEntryKind.Name ? Types[0].Text : null;

    /// <summary>
    /// Gets the names that the frontier references (in its <see cref="Types"/> and its <see cref="ExcludedTypes"/>).
    /// </summary>
    public IEnumerable<string> ReferencedNames => Types.Concat( ExcludedTypes ).Where( e => e.Kind == CrisFrontierEntryKind.Name ).Select( e => e.Text );

    /// <summary>
    /// Reads a frontier from the section where it is written: a frontier is taken whole from its section (its model,
    /// <see cref="CrisFrontierConfiguration"/>, is read on this section only), then its entries are parsed
    /// (see <see cref="Create"/>).
    /// </summary>
    /// <param name="monitor">The monitor that receives the errors.</param>
    /// <param name="value">The section of the frontier.</param>
    /// <returns>The frontier, null on error.</returns>
    public static CrisFrontier? TryRead( IActivityMonitor monitor, ImmutableConfigurationSection value )
    {
        Throw.CheckNotNullArgument( monitor );
        Throw.CheckNotNullArgument( value );
        // An empty object is an empty value (the .NET configuration): its missing "Types" is the error.
        var children = value.GetChildren().ToList();
        if( !string.IsNullOrEmpty( value.Value ) || (children.Count > 0 && IsList( children )) )
        {
            monitor.Error( $"'{value.Path}' must be an object: a frontier is {{ \"Types\": [...], \"ExcludedTypes\": [...] }} (\"{{ \"Types\": [ \"{CrisFrontiers.AllExchangeableName}\" ] }}\" lets every exchangeable type in)." );
            return null;
        }
        var collector = new UserMessageCollector( new CurrentCultureInfo( new TranslationService(), NormalizedCultureInfo.CodeDefault ) );
        bool success = ConfigurationModelReader.TryRead<CrisFrontierConfiguration>( value, value.Path, collector, out var model );
        collector.DumpLogs( monitor );
        return success ? Create( monitor, value.Path, model! ) : null;
    }

    /// <summary>
    /// Creates a frontier from its model: parses its entries. A frontier without <see cref="CrisFrontierConfiguration.Types"/>
    /// is an error ("None" is the explicit empty frontier).
    /// </summary>
    /// <param name="monitor">The monitor that receives the errors.</param>
    /// <param name="path">The configuration path of the frontier.</param>
    /// <param name="model">Its model.</param>
    /// <returns>The frontier, null on error.</returns>
    public static CrisFrontier? Create( IActivityMonitor monitor, string path, CrisFrontierConfiguration model )
    {
        Throw.CheckNotNullArgument( monitor );
        Throw.CheckNotNullOrWhiteSpaceArgument( path );
        Throw.CheckNotNullArgument( model );
        var types = new List<CrisFrontierEntry>();
        var excluded = new List<CrisFrontierEntry>();
        bool success = ReadEntries( monitor, path + ":Types", model.Types, types )
                       & ReadEntries( monitor, path + ":ExcludedTypes", model.ExcludedTypes, excluded );
        if( model.Types.Count == 0 )
        {
            monitor.Error( $"The frontier '{path}' has no \"Types\": it is the union of its \"Types\" minus its \"ExcludedTypes\" (\"{CrisFrontiers.NoneName}\" lets nothing in)." );
            success = false;
        }
        return success ? new CrisFrontier( path, types, excluded ) : null;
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
    static bool IsList( IEnumerable<IConfigurationSection> children )
        => children.All( c => int.TryParse( c.Key, NumberStyles.None, CultureInfo.InvariantCulture, out _ ) );

    static bool ReadEntries( IActivityMonitor monitor, string path, IReadOnlyList<string> texts, List<CrisFrontierEntry> entries )
    {
        bool success = true;
        for( int i = 0; i < texts.Count; i++ )
        {
            var text = texts[i];
            if( string.IsNullOrWhiteSpace( text ) )
            {
                monitor.Error( $"'{path}:{i}' is empty: a frontier entry is a name, a type (\"Namespace.IMyCommand, Assembly\") or the glob of an assembly (\"*, Assembly\"). \"{CrisFrontiers.NoneName}\" lets nothing through." );
                success = false;
                continue;
            }
            var entry = TryParseEntry( text, out var error );
            if( entry == null )
            {
                monitor.Error( $"Invalid '{path}:{i}': {error}" );
                success = false;
            }
            else entries.Add( entry );
        }
        return success;
    }

    /// <summary>
    /// Returns the frontier as it is written: <c>{ "Types": [...] }</c>, with its <c>"ExcludedTypes"</c> when it has some.
    /// </summary>
    /// <returns>A readable string.</returns>
    public override string ToString()
    {
        static string List( IReadOnlyList<CrisFrontierEntry> entries ) => string.Join( ", ", entries.Select( e => $"\"{e.Text}\"" ) );
        return ExcludedTypes.Count == 0
                ? $"{{ \"Types\": [ {List( Types )} ] }}"
                : $"{{ \"Types\": [ {List( Types )} ], \"ExcludedTypes\": [ {List( ExcludedTypes )} ] }}";
    }
}
