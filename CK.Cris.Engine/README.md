# Cris setup-time engine

The assembly that the Cris attributes name by string. It runs at setup time, discovers every command,
event and handler method, checks that they fit together, and exposes the result to the code
generators.

> ℹ️ This assembly carries `[assembly: CK.Setup.IsEngine()]`. An application never references it - it
> is resolved by name at setup time. A test project may and does: every test project of this
> repository references an engine by `ProjectReference`, which is how they get code generation at all.

## It is reached by name, not by reference.

The seven handler attributes of `CK.Cris`, plus `[AmbientServiceValue]`, are `EngineAttribute`s carrying
a string:

```csharp
: base( "CK.Setup.Cris.CommandHandlerAttributeImpl, CK.Cris.Engine" )
```

The types in [`AttributeImpl/`](AttributeImpl) are the other end of those eight strings, plus
[`BaseHandlerAttributeImpl<TAttr>`](AttributeImpl/BaseHandlerAttributeImpl.cs), the base of the seven
handler implementations. `CrisDirectory` carries the ninth one, `[CrisDirectoryEngine]`, the entry point
that the next section describes, and `[assembly: RequiredEngine( "CK.Cris.Engine" )]` on `CK.Cris` makes
a build without this engine fail. None of them is a reference: the declarations compile against nothing,
and this assembly is resolved only when a setup runs.

The implementations are ReaDI handlers (see
[CK.Engine.ReaDI](https://github.com/signature-opensource/CK-Engine/blob/stable/CK.Engine.ReaDI/README.md)):
one handler object per decorated method or property, called in every App that contains the type that
declares it **or a type that inherits it**. A `[CommandHandler]` declared on a base class or on an
interface of an auto service is therefore registered when only the specialized class is in the App, and
an `[AmbientServiceValue]` of a part applies to the commands that mix it in. Its owner is the final class
of the declaring type (`IStObjMap.ToLeaf`). An engine attribute on a member that is not public is an
error (it would never be handled).

## `CrisDirectoryEngineAttributeImpl` builds the directory of each App, in this order.

[`CrisDirectoryEngineAttributeImpl`](CrisDirectoryEngineAttributeImpl.cs) makes the order explicit, as
products of the App:

1. `CreateRegistry` waits for the `IPocoTypeSystem` (a Cris command *is* a Poco: nothing can be
   discovered before) and the legacy map of the App, and returns the internal
   [`CrisTypeRegistry`](CrisTypeRegistry.cs): the commands and events of the App;
2. the handler and ambient value attributes register in it (each one takes the registry, an optional
   product: a handler attribute brings the `CrisDirectory` in its App, only the purely unified App has
   no registry: they register nothing there);
3. `Close` takes the `Closed<CrisTypeRegistry>`, called once every registration is done: it settles the
   ambient values, closes the registration of each type and makes the checks. The result is the public
   `ICrisDirectoryServiceEngine`;
4. `Publish` gives it to the legacy code generators of the App (`LegacyServices`): the executor and the
   receiver find it in their services when the legacy code generation starts;
5. `Emit`, once the legacy code is generated (`LegacyAppCode`), writes the directory
   ([`CrisDirectoryCode`](CrisDirectoryCode.cs)): the handler descriptors, the Cris members of the Poco
   classes and of their factories (the models), and the creation of the `CrisDirectory` with its models;
6. `CreateDescription` returns the [`CrisDescription`](CrisDescription.cs) of the App (public: the
   engines complete it, CK.Cris.AspNet.Engine sets the `"Route"` of the commands), and `Describe`, once
   it is closed, adds it to the `AppDescription` as the section `"Cris"`: the App builder writes it in
   the `architecture.json` of the host and its tables ("The Cris commands") in its `architecture.md`;
7. `CreateFrontierCompiler` returns the [`CrisFrontierCompiler`](Frontiers/CrisFrontierCompiler.cs) of the App:
   the channels compile their frontiers with it (see below).

The purely unified App (a multi-BinPath build) holds the real objects and the IPoco, never the
`CrisDirectory` (a singleton): it has no registry, the handlers of its real objects register nothing.

**The description of the App** (`"Cris"`): the commands (`"Commands"`) and the events (`"Events"`),
ordered by name. A command: `"Name"`, `"Kind"`, `"Exposure"`, `"Target"` (`"Party"` for a party command,
`"EndpointOnly"` for a command that never leaves its receiving endpoint, absent for a singleton command),
`"Result"` (a command with a result),
`"Sensitive"`, `"AmbientValues"`, `"Handler"` (null when the App doesn't handle it),
`"IncomingValidators"`, `"HandlingValidators"`, `"Configurators"`, `"Restorers"`, `"PostHandlers"`, and
`"Route"` when the App has the `CrisAspNetService`. An event: `"Name"`, `"Kind"`, `"Exposure"`,
`"Sensitive"`, `"Handlers"`. Every handler is a `{ "Type", "Method", "Assembly", "Parameter" }`: the owner
class with its assembly, the method and the type of its command, event or part parameter (it identifies an
overload). Never a file or a line of the build machine: a tool reads them from the attribute of the method. A command that the App doesn't handle is an Info of the build (the
description says it: a remote may handle it).

`CrisDirectory` is a sealed class: a public empty constructor for the legacy collector, a private one
with the models that the generated code calls (an `[UnsafeAccessor]`) to provide the instance of the App
to the services before anyone gets it. Nothing is generated by a legacy code generator anymore.

`CrisDirectory` also registers three types on its own behalf, with
`[AlsoRegisterType<ICrisPocoPart, IAmbientValues, ICrisResultError>]`: a test that registers only
`CrisDirectory` still gets a working error type and ambient values Poco.

## The frontiers are parsed here, checked twice, and compiled with the types of each App.

A frontier (see the README of CK.Cris) is a `[Compile]` value that only the build reads: the
`"Frontiers"` of the "Cris" configurable singleton (the named ones), the `"Frontier"` of a channel (a
remote's `"CrisChannel"`). One parser serves every reader:

- [`CrisFrontier`](Frontiers/CrisFrontier.cs) parses a frontier, its model `CrisFrontierConfiguration` (always an
  object, `{ "Types", "ExcludedTypes" }`, read whole from the section where it is written: `TryRead`), whose entries are
  names, assembly qualified type names (only the assembly name is kept) or globs (`"*, Assembly"`). This is the syntax
  only.
- [`CrisFrontiers`](Frontiers/CrisFrontiers.cs) reads the named frontiers: each one parses, its names are
  "AllExchangeable", "None" (reserved) or another named frontier, and none references itself. It names the run
  time filters: a reserved name is its own filter, a named frontier is `"Frontier:{Name}"`.
- [`CrisAppBuilderContributor`](Frontiers/CrisAppBuilderContributor.cs) checks the named frontiers of each App
  when the App builder reads the "ckonf.jsonc" (`"Cris:Frontiers"`): the errors show when the configurator
  saves. The contributors of the channels take it to check the names of their frontiers (`GetFrontiers`).
  `CrisAppBuilderContributor.ReadFrontiers` reads the named frontiers of the configuration of an App.
- [`CrisFrontierCompiler`](Frontiers/CrisFrontierCompiler.cs), a product of the App, compiles a frontier into a
  Poco type set with the types of the App: the union of its `"Types"` (a name is its set, a type is itself, a
  glob is the exchangeable Poco families, named records and enums of the assembly but the private commands and
  events), the closure computed by the Poco type system, minus its `"ExcludedTypes"` and the types that require
  them. A type that is not an exchangeable Poco type of the App, or that is `[Private]`, is an error; a glob
  that matches nothing is a warning. A named frontier is compiled once, in the Apps that reference it only.
  Registering the sets as run time filters is the job of the channels (they add their protocol's types).

Outside a run, the configurator's plugin [CK.Cris.CKonf](../CK.Cris.CKonf/README.md) uses the same code: a
`CrisFrontierCompiler` is built from a Poco type system and the named frontiers (the exposures are read on the
interfaces: `CrisType.GetExposure`, `CrisType.IsCrisType`, `CrisType.IsCommand`), `TryCompile` with an `entryProblem`
callback gives each problem with its entry (and checks every entry: an unknown name doesn't stop the check of the
others; `CrisFrontiers.CheckNames` has the same callback), `FindType` and `GetGlobTypes` describe an entry.

## `CrisType` is the discovered model, and it is stricter than the runtime one.

[`CrisType`](CrisType.cs) is the engine's view of one command or event, and where `ICrisPocoModel`
exposes a flat `Handlers` array at runtime, this separates them by kind:
`CommandHandler` (at most one), `IncomingValidators`, `AmbientServicesConfigurators`,
`AmbientServicesRestorers`, `HandlingValidators`, `PostHandlers`, `EventHandlers`.

## `CloseRegistration` is the gate, and it runs after everything else.

The registration methods accept handlers without filtering much on the kind of type:
`AddMultiTargetHandler` only drops (with a warning) a `[LocalEventHandler]` on a type that is not a
local event.
The rule by kind lives in [`CrisType.CloseRegistration`](CrisType.cs), which runs once per type, when the
registry is closed, and **empties handler lists by kind**:

| Handler | Command | Local event | Caller-only event |
|---------|---------|--------------|-------------------|
| `[IncomingValidator]` | kept, **even when the command has no handler** | erased | erased |
| `[ConfigureAmbientServices]` | kept if handled | **kept if the event has handlers** | erased |
| `[RestoreAmbientServices]` | kept if handled | kept if the event has handlers | erased |
| `[CommandHandlingValidator]`, `[CommandPostHandler]` | kept if handled | erased | erased |
| `[LocalEventHandler]` | - | the handlers themselves | warns at registration |

`IncomingValidators`, `HandlingValidators` and `PostHandlers` are therefore empty on every event kind,
while `AmbientServicesConfigurators` and `AmbientServicesRestorers` are kept on a handled local event.

The validators-on-an-unhandled-command case is deliberate and the code says why:

> Whether the command is handled or not is not the problem of the incoming validators: this enables
> `RawCrisReceiver` to be used in a "relay" gateway.

**Three places tell it.** Besides the *"will never be called"* warning of a `[LocalEventHandler]` on a
type that is not a local event, `CloseRegistration` logs an info for an unhandled command (an App may
receive commands that another party handles):
*"Command '...' is not handled. Forgetting N validator, N ambient service configurators, N ambient
service restorers and N post handlers."*, and warns for an unhandled local event: *"Local event '...' is
not handled. Forgetting N ambient service configurators and N ambient service restorers."* The
"Forgetting" messages are the ones to grep for when a handler silently does nothing.

`IsHandled` combines the two shapes: a command needs its handler, an event needs at least one.

A "multi target" handler is one that *may* target several types: a method taking a **part** hits every
command mixing that part in. It may equally take one concrete command or event, and it still lands in
a [`MultiTargetHandlerList`](HandlerMethods/MultiTargetHandlerList.cs) - the list type says how many
types a kind of handler *can* reach, not how many this one does. The command handler is a single
[`HandlerMethod`](HandlerMethods/HandlerMethod.cs) because a command has at most one.

## The ambient value checks.

[`AmbientServiceValueAttributeImpl`](AttributeImpl/AmbientServiceValueAttributeImpl.cs) checks the
property is nullable and registers it with its `IsSafe` flag, then
[`CrisTypeRegistry.SettleAmbientValues`](CrisTypeRegistry.SettleAmbientValues.cs) pairs each one with
its `IAmbientValues` twin. The two failure directions are deliberately unequal:

- a **surplus** of `[AmbientServiceValue]` properties over `IAmbientValues` fields is an **error**,
  and the message writes out the declaration to add: *"Are you missing a `IXXXAmbientValues :
  IAmbientValues` secondary Poco definition with the following properties?"*;
- an `IAmbientValues` field with **no `[AmbientServiceValue]`** is only an **Info** - a value can
  legitimately be collected without any command carrying it;
- a type mismatch between a pair is an error. The comparison is made against the nullable form of the
  `IAmbientValues` field, so the twin may be declared nullable or not.

A value is **safe** as soon as one of its `[AmbientServiceValue]` definitions has `IsSafe` set. For
each handled command or event, `CrisTypeRegistry.CheckSafeAmbientValues` then **warns** when a safe
ambient value is checked by no `[IncomingValidator]` (none of them takes a parameter that exposes the
property): *"Safe ambient value '...' of '...' is checked by no [IncomingValidator]: any caller can state
it."* It is a warning, not an error.

The rest of the contract is not verified: nothing checks that a safe value has no configurator, nor
that an unsafe one has a configurator, nor that a `[CommandPostHandler]` fills the `IAmbientValues`
twin (a missing post handler leaves the collected value at its default).

An `ICommandEndpointOnly` command that is handled cannot have `[ConfigureAmbientServices]` methods:
this is an error.

## What it produces, and what it does not.

This package builds the model and generates `CrisDirectory`. It does **not** generate the execution
code - `RawCrisExecutor` and `RawCrisReceiver` are implemented by a separate engine that consumes
`ICrisDirectoryServiceEngine` from here. The split lets the directory exist in a build that never
executes a command, such as one that only projects the Poco types to TypeScript.

[`VariableCachedServices`](VariableCachedServices.cs) is the shared helper that both generators use to
emit service resolution once per generated method rather than per handler call.

## Requires.

- `CK.Cris`, the declarations it interprets.
- `CK.Engine` for the ReaDI handlers (`EngineAttributeImpl`, `AppGenContext`) and the products of the
  legacy engine (`LegacyEngineMap`, `LegacyServices`).
- `CK.StObj.Runtime` for `CSCodeGeneratorType` and the engine map.
- `CK.CodeGen` for the emitted C#.
