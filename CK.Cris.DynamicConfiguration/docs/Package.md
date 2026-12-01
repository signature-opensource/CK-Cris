The dynamic configuration of an application: the `[Run]` values of its configurable singletons and
real objects are changed while it runs by commands, and the changes are kept.

The properties are the `[Run]` values of the configurable singletons and real objects of the App (`RunPropertyDirectory`).
The generated code of the App sets their configured value at start; they are changed while it runs by the commands of
CK.IO.DynamicConfiguration (`DynamicConfigurationService`, `DynamicConfigurationHandlers`). The changes are kept by an
optional `IDynamicConfigurationStore`: a recorded change is applied again at start unless the configured value changed
since then. Its engine, CK.Cris.DynamicConfiguration.Engine, generates the directory and its accessors.
