using CK.Core;
using CK.Engine.ReaDI;
using CK.TypeCache;
using System.Reflection;

namespace CK.Setup.Cris;

/// <summary>
/// Base class of the implementations of the handler attributes ([CommandHandler], [CommandPostHandler],
/// [IncomingValidator], [CommandHandlingValidator], [ConfigureAmbientServices], [RestoreAmbientServices] and
/// [LocalEventHandler]): registers the decorated method in the <see cref="CrisTypeRegistry"/> of the App. Its owner is
/// the final class of the type that declares it (the decorated method can be declared by a base class).
/// </summary>
/// <typeparam name="TAttr">The attribute type.</typeparam>
abstract class BaseHandlerAttributeImpl<TAttr> : EngineAttributeImpl<CachedMethod, TAttr>
    where TAttr : EngineAttribute
{
    /// <summary>
    /// Registers the handler method in the registry of the App. A handler attribute brings the
    /// <see cref="CK.Cris.CrisDirectory"/> in the App of its type (its [AlsoRegisterType]): only the purely unified App
    /// has no registry (it holds the real objects, never the directory, a singleton): nothing is registered there.
    /// </summary>
    [ReaDI]
    public void Register( IActivityMonitor monitor, AppGenContext app, LegacyEngineMap map, CrisTypeRegistry? registry = null )
    {
        if( registry == null )
        {
            Throw.DebugAssert( "A handler brings the CrisDirectory: only the purely unified App has no registry.", app.IsUnifiedPure );
            return;
        }
        var type = DecoratedItem.DeclaringType.Type;
        var method = DecoratedItem.MethodInfo;
        IStObjFinalClass? impl = map.EngineMap.ToLeaf( type );
        if( impl == null )
        {
            monitor.Warn( $"Ignoring method '[{AttributeName}] {type.FullName}.{method.Name}'. Type is not a Auto Service or a Real Object." );
            return;
        }
        // On error, the registry logs it: the action fails.
        DoRegister( monitor, map.EngineMap, registry, impl, method );
    }

    private protected abstract void DoRegister( IActivityMonitor monitor,
                                                IStObjMap engineMap,
                                                CrisTypeRegistry registry,
                                                IStObjFinalClass impl,
                                                MethodInfo method );
}
