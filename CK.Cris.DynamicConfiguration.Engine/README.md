# CK.Cris.DynamicConfiguration.Engine

Generates the `RunPropertyDirectory` of CK.Cris.DynamicConfiguration: `RunPropertyDirectoryEngineAttributeImpl` is the
implementation of its `[RunPropertyDirectoryEngine]` attribute, a ReaDI handler called in every App that contains the
directory.

- **The run properties** are the `[Run]` values of the configurable singletons and of the configurable real objects of
  the App (`AppGenContext.TryGetConfigurableTypes` of CK.Engine.Core, `ConfigurationRunValue.TryCollect` of
  CK.ConfigurationReader: the rules of a run value are written once). Their path is the name of the configurable type,
  then the path of the value in its model (`"CrisExecutionHost:ParallelRunnerCount"`).
- **Their accessors are typed**, from the root services (no reflection at run time): the owner of a value is a singleton
  of the App.
- **The ones that the configuration of the App restricts below Run** (`BinPathConfiguration.LockedRunValues`, written
  by the App builder from the `"$LOCK"`) are generated as not changeable.
- **The directory is created by the generated code** (its private constructor, through an `[UnsafeAccessor]`) and
  provided to the registration of the services (the generated `EndpointHelper.ProvideInstance`), before anyone gets it.
