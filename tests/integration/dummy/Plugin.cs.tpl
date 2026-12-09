using System;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Plugins;
using MediaBrowser.Model.Plugins;
using MediaBrowser.Model.Serialization;

namespace DummyNS;

public class Plugin : BasePlugin<BasePluginConfiguration>
{
    public Plugin(IApplicationPaths p, IXmlSerializer x) : base(p, x) { }
    public override string Name => "NAME";
    public override Guid Id => Guid.Parse("GUID");
}
