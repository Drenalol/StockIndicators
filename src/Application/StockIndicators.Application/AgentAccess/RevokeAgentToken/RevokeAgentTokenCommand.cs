using MediatR;
using StockIndicators.Application.Configuration.Commands;
using StockIndicators.Application.Configuration.Validation;

namespace StockIndicators.Application.AgentAccess.RevokeAgentToken;

/// <summary>
/// Takes a credential away. Removal rather than a disabled flag: a token that is kept but switched
/// off is a row an operator has to reason about, and revoking is never reversible anyway, because
/// the secret was never stored.
/// </summary>
public record RevokeAgentTokenCommand(string Id) : ICommand;

public class RevokeAgentTokenCommandHandler : IRequestHandler<RevokeAgentTokenCommand>
{
  private readonly IAgentTokenStore _tokens;

  public RevokeAgentTokenCommandHandler(IAgentTokenStore tokens) => _tokens = tokens;

  public async Task Handle(RevokeAgentTokenCommand request, CancellationToken cancellationToken)
  {
    // The settings page never offers this id, so reaching it means asking for the environment
    // token: say that, instead of a 404 that reads as "the row is missing".
    if (request.Id == AgentPrincipal.EnvironmentTokenId)
      throw new ValidationException("The token from the environment is not revoked here: remove AgentAccess:Token and restart", null);

    if (!await _tokens.DeleteAsync(request.Id, cancellationToken))
      throw new AgentTokenNotFoundException(request.Id);
  }
}

public class AgentTokenNotFoundException(string id) : NotFoundException($"There is no access token '{id}' to revoke.");
