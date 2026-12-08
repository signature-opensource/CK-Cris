using CK.Core;
using CK.Cris;
using CK.Engine.ReaDI;
using System.Reflection;

namespace CK.Setup.Cris;

[ReaDI]
sealed class CommandHandlerAttributeImpl : BaseHandlerAttributeImpl<CommandHandlerAttribute>
{
    private protected override void DoRegister( IActivityMonitor monitor,
                                                IStObjMap engineMap,
                                                CrisTypeRegistry registry,
                                                IStObjFinalClass impl,
                                                MethodInfo method )
    {
        registry.RegisterCommandHandler( monitor, impl, method, Attribute.AllowUnclosedCommand, Attribute.FileName, Attribute.LineNumber );
    }
}
