using MediatR;
using Microsoft.Extensions.Options;
using StockIndicators.Application.Configuration.Queries;
using StockIndicators.Contracts.AgentAccess;

namespace StockIndicators.Application.AgentAccess.GetAgentTokens;

public record GetAgentTokensQuery : IQuery<AgentAccessDto>;

/// <summary>
/// What machine access looks like from the settings page: the stored credentials, plus the fact
/// that an environment token may be in play without being a row anyone can delete.
/// </summary>
public class GetAgentTokensQueryHandler : IRequestHandler<GetAgentTokensQuery, AgentAccessDto>
{
  private readonly IAgentTokenStore _tokens;
  private readonly IOptions<AgentAccessOptions> _options;

  public GetAgentTokensQueryHandler(IAgentTokenStore tokens, IOptions<AgentAccessOptions> options)
  {
    _tokens = tokens;
    _options = options;
  }

  public async Task<AgentAccessDto> Handle(GetAgentTokensQuery request, CancellationToken cancellationToken)
  {
    var stored = await _tokens.GetAllAsync(cancellationToken);
    var options = _options.Value;

    var tokens = stored
      .Select(token => new AgentTokenDto(token.Id, token.Name, token.Hint, token.ReadOnly, token.Created, token.LastUsed))
      .ToList();

    return new AgentAccessDto(
      options.IsConfigured || tokens.Count > 0,
      options.IsConfigured,
      options.ReadOnly,
      tokens);
  }
}
