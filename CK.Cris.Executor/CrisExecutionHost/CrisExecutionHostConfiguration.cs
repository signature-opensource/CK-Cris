using CK.Core;
using System;
using System.Threading;

namespace CK.Cris;

/// <summary>
/// The "CrisExecutionHost" configurable singleton of an App: the configuration of its <see cref="CrisExecutionHost"/>.
/// <para>
/// It is configured by the root key <c>"CrisExecutionHost"</c> of the App (it is its own configuration model), in the
/// App's "ckonf.jsonc" and in the host's configuration:
/// <code>
/// "CrisExecutionHost": { "ParallelRunnerCount": 4 }
/// </code>
/// It has no activation: it applies in every App whose type set holds it. The generated code creates it, sets its
/// values and registers it: the <see cref="CrisExecutionHost"/> receives it configured.
/// </para>
/// <para>
/// Its <see cref="ParallelRunnerCount"/> can change while the application runs (see CK.Cris.DynamicConfiguration): its
/// path is <c>"CrisExecutionHost:ParallelRunnerCount"</c>.
/// </para>
/// </summary>
[ConfigurableSingleton( "CrisExecutionHost" )]
public sealed class CrisExecutionHostConfiguration : IConfigurableSingletonAutoService
{
    int _parallelRunnerCount = 1;

    /// <summary>
    /// Gets or sets the number of parallel runners that handle the submitted commands: between 1 and 1000 (the setter
    /// throws an <see cref="ArgumentOutOfRangeException"/> otherwise). Defaults to 1.
    /// <para>
    /// This is a <see cref="ConfigurationLevel.Run"/> value: it can be changed while the application runs. The setter is
    /// thread safe and raises <see cref="ParallelRunnerCountChanged"/> when the value changes.
    /// </para>
    /// </summary>
    [Run]
    public int ParallelRunnerCount
    {
        get => _parallelRunnerCount;
        set
        {
            Throw.CheckOutOfRangeArgument( value >= 1 && value <= 1000 );
            if( Interlocked.Exchange( ref _parallelRunnerCount, value ) != value )
            {
                ParallelRunnerCountChanged?.Invoke( this );
            }
        }
    }

    /// <summary>
    /// Raised by the setter of <see cref="ParallelRunnerCount"/> (synchronously, on the thread that sets it) when the
    /// value changes.
    /// </summary>
    public event Action<CrisExecutionHostConfiguration>? ParallelRunnerCountChanged;
}
