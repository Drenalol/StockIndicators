using MediatR;
using StockIndicators.Application.Configuration.Commands;
using StockIndicators.Contracts.AgentAccess;

namespace StockIndicators.Application.AgentAccess.CreateAgentToken;

/// <summary>
/// A new machine credential. There is nothing to validate about it: the label is the operator's own
/// note and a blank one becomes a default rather than a 400, because the answer to "what should I
/// call this token" must never be a reason for a form to fail after the secret was minted.
/// </summary>
public record CreateAgentTokenCommand(string? Name, bool ReadOnly) : ICommand<CreatedAgentTokenDto>;

public class CreateAgentTokenCommandHandler : IRequestHandler<CreateAgentTokenCommand, CreatedAgentTokenDto>
{
  private readonly IAgentTokenStore _tokens;

  public CreateAgentTokenCommandHandler(IAgentTokenStore tokens) => _tokens = tokens;

  public async Task<CreatedAgentTokenDto> Handle(CreateAgentTokenCommand request, CancellationToken cancellationToken)
  {
    var created = await _tokens.CreateAsync(request.Name, request.ReadOnly, cancellationToken);

    return new CreatedAgentTokenDto(
      created.Token.Id,
      created.Token.Name,
      created.Secret,
      created.Token.ReadOnly,
      created.Token.Created);
  }
}
