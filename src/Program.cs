using MacroDeck.Plugin.Hosting;
using MacroDeck.Plugin.Serilog;
using Magnifier;
using Magnifier.Lens;
using Magnifier.Platform.Mac;
using Magnifier.Platform.Windows;
using Microsoft.Extensions.DependencyInjection;

// Identity, description and icon are not set here: they come from manifest.json at the content root.
// Strings is generated from Localization/*.resx, so UseLocalization is what makes every LocalizedString
// below resolve in the user's language rather than falling back to its key.
var plugin = MacroDeckPlugin.CreatePlugin(args)
	.UseMacroDeckLogging()
	.UseLocalization(Strings.LocalizationCatalog)
	.ConfigureServices((_, services) =>
	{
		if (OperatingSystem.IsMacOS())
		{
			services.AddSingleton<ILensPlatform, MacLensPlatform>();
		}
		else if (OperatingSystem.IsWindows())
		{
			services.AddSingleton<ILensPlatform, WindowsLensPlatform>();
		}
		else
		{
			services.AddSingleton<ILensPlatform, UnsupportedLensPlatform>();
		}

		services.AddSingleton<MagnifierSession>();
	})
	.RegisterIntegration<PluginIntegration>()
	.Build();

var running = plugin.RunAsync();

// AppKit only works on the process's real main thread, which an await would give up.
if (OperatingSystem.IsMacOS())
{
	MacMainThread.Run(running);
}

await running;
