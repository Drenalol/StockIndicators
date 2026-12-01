using MediatR;
using Microsoft.Extensions.Hosting;
using Serilog;
using StockIndicators.Application.Configuration.Commands;
using StockIndicators.Application.Configuration.Validation;

namespace StockIndicators.Application.AgentAccess.RestartInstance;

/// <summary>
/// Asks this process to stop, so whatever supervises it starts it again with the configuration it
/// reads at startup - which is the whole story for providers: which of them exist at all is decided
/// while the application composes itself, so storing a key never makes a provider appear.
/// <para>
/// An explicit confirmation is required because the answer is not "the instance is restarting": if
/// nothing supervises the process, it stays down. A Docker Compose service without a restart policy
/// is exactly that installation, which is why the packaging of this project ships
/// <c>restart: unless-stopped</c> and the answer says what it did.
/// </para>
/// </summary>
public record RestartInstanceCommand(bool Confirmed) : ICommand<InstanceRestartResult>;

/// <summary>
/// <param name="Scheduled">The process is stopping.</param>
/// <param name="Note">What the caller should expect next, including the case where "restarted" means "stopped".</param>
/// </summary>
public sealed record InstanceRestartResult(bool Scheduled, string Note);

public class RestartInstanceCommandHandler : IRequestHandler<RestartInstanceCommand, InstanceRestartResult>
{
  /// <summary>
  /// Long enough for the response carrying this answer to be written and flushed, short enough that
  /// nobody waits on it. Stopping the host also waits for in-flight requests, so this is not a race
  /// with the caller's own read of the answer.
  /// </summary>
  private static readonly TimeSpan Grace = TimeSpan.FromMilliseconds(500);

  private readonly IHostApplicationLifetime _lifetime;
  private readonly ILogger _logger;

  public RestartInstanceCommandHandler(IHostApplicationLifetime lifetime, ILogger logger)
  {
    _lifetime = lifetime;
    _logger = logger.ForContext<RestartInstanceCommandHandler>();
  }

  public Task<InstanceRestartResult> Handle(RestartInstanceCommand request, CancellationToken cancellationToken)
  {
    if (!request.Confirmed)
      throw new ValidationException("Restarting the instance stops in-flight work and needs an explicit confirmation.", null);

    var caller = System.Diagnostics.Activity.Current?.RootId;

    _logger.Warning("Instance restart requested (trace {TraceId}): the process is stopping", caller);

    Task.Run(async () =>
    {
      try
      {
        await Task.Delay(Grace, CancellationToken.None);
      }
      catch (TaskCanceledException)
      {
        // the process is already going away, which is the only way this can happen
      }

      _lifetime.StopApplication();
    });

    return Task.FromResult(new InstanceRestartResult(
      true,
      "The application is stopping now. It comes back only if something supervises it (docker compose with restart: unless-stopped, systemd, a Kubernetes restart policy); if it stays unreachable, start it yourself."));
  }
}
