using CK.Core;
using System;
using System.Collections.Generic;
using System.Linq;

namespace CK.Cris.DynamicConfiguration;

/// <summary>
/// The run properties of the App: the <see cref="RunAttribute"/> values of its configurable singletons and of its
/// configurable real objects (see <see cref="ConfigurableSingletonAttribute"/> and <see cref="ConfigurableRealObjectAttribute"/>),
/// with their typed accessors.
/// <para>
/// Its content is generated: the engine (CK.Cris.DynamicConfiguration.Engine) emits the code that creates the directory
/// of the App with its properties and provides it to the services, before anyone gets it (no reflection at run time).
/// </para>
/// </summary>
[RunPropertyDirectoryEngine]
public sealed class RunPropertyDirectory : ISingletonAutoService
{
    readonly IReadOnlyList<RunProperty> _properties;
    Dictionary<string, RunProperty>? _byPath;

    /// <summary>
    /// Initializes an empty directory. The directory of an App is created by its generated code, with its properties.
    /// </summary>
    public RunPropertyDirectory()
    {
        _properties = [];
    }

    // Called by the generated code of the App (an [UnsafeAccessor]).
    RunPropertyDirectory( RunProperty[] properties )
    {
        _properties = properties;
    }

    /// <summary>
    /// Gets the run properties, ordered by their path.
    /// </summary>
    public IReadOnlyList<RunProperty> Properties => _properties;

    /// <summary>
    /// Finds a property by its path (case insensitive).
    /// </summary>
    /// <param name="path">The path of the property.</param>
    /// <returns>The property or null.</returns>
    public RunProperty? Find( string path )
    {
        _byPath ??= _properties.ToDictionary( p => p.Path, StringComparer.OrdinalIgnoreCase );
        return _byPath.GetValueOrDefault( path );
    }
}
