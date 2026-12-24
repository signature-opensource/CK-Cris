# CK.Cris.CKonf

The configurator's plugin of CK.Cris (see [CK.CKonf.Abstractions](https://github.com/signature-opensource/CK-Engine/blob/stable/CK.CKonf.Abstractions/README.md)):
it analyzes the frontiers (`CrisFrontierConfiguration`) of an edited configuration as the build reads and compiles them,
with the code of [CK.Cris.Engine](../CK.Cris.Engine/README.md) at the version of the edited solution.

`CrisCKonfPlugin` registers `CrisFrontierAnalyzer` for the frontier model. For each frontier, the report has:

- **its entries**, by path (`"...:Types:0"`, `"...:ExcludedTypes:1"`): their kind (`Name`, `Type`, `Glob`, or
  `Invalid`), what they are ("Every exchangeable type.", "The named frontier { ... }.", "Command (Internal).",
  "Record.", "3 exchangeable types.") and their state: known, unknown (a name that is not a named frontier of the App,
  a type that is not a Poco type of the App) or refused (an invalid entry, a type that is not exchangeable or that is
  `[Private]`);
- **its problems**, on the path of their entry when they have one: an invalid or empty entry, an unknown name or type
  (with the fix "RemoveEntry"), a type that is not exchangeable or that is `[Private]` (errors), a glob that matches
  nothing (a warning); on the path of the frontier: an invalid value, no `"Types"`, an error of a named frontier that
  it references;
- **the preview "Commands"** (`CrisFrontierAnalyzer.CommandsPreview`): the commands of the compiled frontier (its
  closure, minus its exclusions and the types that require them), by assembly, each with its full name, its assembly
  and its exposure. A downstream analyzer that knows the actual set replaces it: `CKonfReport.RemovePreviews`, then
  `CrisFrontierAnalyzer.AddCommandsPreview( report, set )` (the frontier of a client sends its public commands only);
- **the preview "All types"** (`CrisFrontierAnalyzer.TypesPreview`): every Poco type of the compiled frontier, by name,
  with its kind ("Command", "Event", "PrimaryPoco", "List"...). It is long (the collections, the basic types and the
  abstract Pocos are in it): it is for the diagnosis. A downstream analyzer replaces it the same way, with
  `AddTypesPreview( report, set, protocol )`: " (protocol)" follows the kind of the types that the protocol brings.

The named frontiers are the `"Cris:Frontiers"` of the App's configuration, the types are the App's Poco type system
(`ICKonfApp.GetPocoTypeSystem`): both are read once per App. When they can't be read, the entries are reported unknown
with a warning on the frontier.

The analyzers of downstream packages complete the report when the frontier is the one of a client or a channel. They
share the named frontiers and the compiler of the App: `CrisFrontierContext.Get( monitor, app )` (its `Error` says why
they are not available).
