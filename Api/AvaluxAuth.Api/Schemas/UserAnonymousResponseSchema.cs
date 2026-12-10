namespace AvaluxAuth.Api.Schemas;

/// <summary>
/// R-03: the fast "is this user a guest?" answer of the service API.
/// </summary>
public class UserAnonymousResponseSchema
{
    public required bool IsAnonymous { get; init; }
}
