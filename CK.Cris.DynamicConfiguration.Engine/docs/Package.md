The engine of CK.Cris.DynamicConfiguration: generates the accessors of the `[Run]` values of
the configurable singletons and real objects of an App (no reflection at run time).

It generates the code that creates the `RunPropertyDirectory` of an App, with the typed accessors of these values; the
ones that the configuration restricts below Run (a `"$LOCK"`) are configured at start, not changed. Referenced by the
builders.
