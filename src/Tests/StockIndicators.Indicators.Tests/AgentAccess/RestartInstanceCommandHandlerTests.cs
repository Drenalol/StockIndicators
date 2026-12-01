using StockIndicators.Application.AgentAccess.RestartInstance;
using StockIndicators.Application.Configuration.Validation;
using Moq;
using Xunit;

namespace StockIndicators.Indicators.Tests.AgentAccess;

/// <summary>
/// Asking a process to stop is the one thing an agent cannot undo from the outside, so the command
/// has to be explicit about both halves of it: nothing happens without a confirmation, and the
/// answer says what happens next, including the case where "restarted" means "stopped".
/// </summary>
public class RestartInstanceCommandHandlerTests
{
  [Fact]
  public async Task WithoutAConfirmationNothingStops()
  {
    var lifetime = new Mock<Microsoft.Extensions.Hosting.IHostApplicationLifetime>();
    var handler = new RestartInstanceCommandHandler(lifetime.Object, Serilog.Core.Logger.None);

    var error = await Assert.ThrowsAsync<ValidationException>(() => handler.Handle(new RestartInstanceCommand(false), CancellationToken.None));

    Assert.Contains("confirmation", error.Message, StringComparison.OrdinalIgnoreCase);
    lifetime.Verify(l => l.StopApplication(), Times.Never);
  }

  [Fact]
  public async Task AConfirmedRestartStopsTheProcessAndSaysWhatComesBack()
  {
    var stopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    var lifetime = new Mock<Microsoft.Extensions.Hosting.IHostApplicationLifetime>();
    lifetime.Setup(l => l.StopApplication()).Callback(() => stopped.TrySetResult());

    var handler = new RestartInstanceCommandHandler(lifetime.Object, Serilog.Core.Logger.None);

    var result = await handler.Handle(new RestartInstanceCommand(true), CancellationToken.None);

    // The answer is written before the process goes: the grace the handler takes exists so that this
    // caller reads why it is about to be disconnected.
    Assert.True(result.Scheduled);
    Assert.Contains("supervises", result.Note, StringComparison.OrdinalIgnoreCase);
    Assert.Contains("restart: unless-stopped", result.Note, StringComparison.OrdinalIgnoreCase);

    await stopped.Task.WaitAsync(TimeSpan.FromSeconds(5));
  }
}
