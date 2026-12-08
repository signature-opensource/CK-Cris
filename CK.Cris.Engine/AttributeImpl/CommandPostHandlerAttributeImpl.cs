using CK.Core;
using CK.Cris;
using CK.Engine.ReaDI;
using System.Reflection;

namespace CK.Setup.Cris;

[ReaDI]
sealed class CommandPostHandlerAttributeImpl : BaseHandlerAttributeImpl<CommandPostHandlerAttribute>
{
    private protected override void DoRegister( IActivityMonitor monitor,
                                                IStObjMap engineMap,
                                                CrisTypeRegistry registry,
                                                IStObjFinalClass impl,
                                                MethodInfo method )
    {
        registry.RegisterCommandPostHandler( monitor, impl, method, Attribute.FileName, Attribute.LineNumber );
    }
}
