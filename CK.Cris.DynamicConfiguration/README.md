# CK.Cris.DynamicConfiguration

The dynamic configuration of an application: the values that its code can change while it runs.

## The run properties

A configurable singleton of the App (`[ConfigurableSingleton( "X" )]`, an `IConfigurableSingletonAutoService`) or a
configurable real object (`[ConfigurableRealObject( "X" )]`) is its own configuration model; its values that can change
at any time are `[Run]` (from CK.Cris.Executor's `CrisExecutionHostConfiguration`):

```csharp
[ConfigurableSingleton( "CrisExecutionHost" )]
public sealed class CrisExecutionHostConfiguration : IConfigurableSingletonAutoService
{
    [Run]
    public int ParallelRunnerCount { get => ...; set { Throw.CheckOutOfRangeArgument( value >= 1 && value <= 1000 ); ... } }

    public event Action<CrisExecutionHostConfiguration>? ParallelRunnerCountChanged;
}
```

- **The declaration is a contract** (`ConfigurationRunValue` of CK.ConfigurationReader checks it): the value is a basic
  one (a number, a boolean, a string, an enum, a `TimeSpan`, a `Guid`) with a public `set` (not an `init`). The setter
  is thread safe and validates (it throws on an invalid value: an invalid configured value fails the start). A nested
  model is entered for its own `[Run]` values (`"X:Options:Delay"`).
- **The behavior is in what depends on the configuration object:** `CrisExecutionHost` receives its
  `CrisExecutionHostConfiguration` configured, starts with its value and follows its change event.
- **The configured value is set at start by the generated code of the App**, with or without this package: the
  configurable singleton is created, configured and registered before anyone gets it.
- **The path of a run value** is the name of its configurable type, then its path in the model:
  `CrisExecutionHost:ParallelRunnerCount`, the same in the App's `ckonf.jsonc`
  (`"CrisExecutionHost": { "ParallelRunnerCount": 4 }`, or `Defaults:App` of the central one for every App) and in
  the host's `appsettings.json`. It is restricted by a `"$LOCK"` like any value
  (`"$LOCK": { "CrisExecutionHost:ParallelRunnerCount": "Init" }`): restricted to `Init`, it is configured at start,
  not changed; to `Compile`, it is burnt.

`RunPropertyDirectory` lists them, with typed accessors (no reflection at run time): the engine
(CK.Cris.DynamicConfiguration.Engine, the implementation of its `[RunPropertyDirectoryEngine]`) emits the code that
creates the directory of the App and provides it to the services.

## The `DynamicConfigurationService`

- **At start** (it is an `IHostedService`), a recorded change is applied again, unless the configured value changed
  since it was recorded: the configuration then wins (the latest decision) and the record is dropped. The configured
  values themselves are not its business: the generated code of the App already set them.
- **A change** (`Configure`) compares the current value (the optimistic concurrency), converts the new one, sets it (the
  setter validates) and records it in the optional `IDynamicConfigurationStore` (CK.AppIdentity.DynamicConfiguration
  keeps it in the store of the App's root party).

## The commands

`DynamicConfigurationHandlers` handles the commands of CK.IO.DynamicConfiguration: `IConfigurePropertyCommand` (a
failure has the reason in its message: the actual value on a conflict, the error of the setter...) and
`IGetRunPropertiesQCommand` (the properties that can be changed, with their current value). They are party commands at
the Critical level; a change made while impersonating is refused.
