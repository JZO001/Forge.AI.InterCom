using Forge.AI.InterCom.Cli;
using Forge.AI.InterCom.Hosting;

using var cancellation = new CancellationTokenSource();
Console.CancelKeyPress += (_, eventArgs) =>
{
    eventArgs.Cancel = true;
    cancellation.Cancel();
};

return await CommandLine.RunAsync(args, ToolContext.FromProcess(), cancellation.Token).ConfigureAwait(false);
