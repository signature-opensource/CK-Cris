using CK.Core;
using System;

namespace CK.Cris.DynamicConfiguration;

/// <summary>
/// Binds <see cref="RunPropertyDirectory"/> to its engine: its implementation
/// (CK.Setup.RunPropertyDirectoryEngineAttributeImpl in CK.Cris.DynamicConfiguration.Engine) emits, in every App that
/// contains the decorated type, the code that creates the directory with the run properties of the App.
/// </summary>
[AttributeUsage( AttributeTargets.Class, AllowMultiple = false, Inherited = false )]
public sealed class RunPropertyDirectoryEngineAttribute : EngineAttribute
{
    /// <summary>
    /// Initializes a new <see cref="RunPropertyDirectoryEngineAttribute"/>.
    /// </summary>
    public RunPropertyDirectoryEngineAttribute()
        : base( "CK.Setup.RunPropertyDirectoryEngineAttributeImpl, CK.Cris.DynamicConfiguration.Engine" )
    {
    }
}
