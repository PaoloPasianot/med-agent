using System.Text;
using MedAgent.Cli;
using MedAgent.Core.Configuration;

// Su Windows la console non è in UTF-8 per conto suo.
Console.OutputEncoding = Encoding.UTF8;
Console.InputEncoding = Encoding.UTF8;

using var interrupt = new ConsoleInterrupt();
var app = new CliApp(AppPaths.FromEnvironment(), Console.In, Console.Out, Console.Error, interrupt);
return await app.RunAsync(args);
