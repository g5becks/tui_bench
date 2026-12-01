using Microsoft.Extensions.Hosting;
using RazorConsole.Core;

var builder = Host.CreateDefaultBuilder(args)
    .UseRazorConsole<Probe.RazorConsole.ProbeApp>();

using var host = builder.Build();
await host.RunAsync();
