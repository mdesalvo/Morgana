using System.ComponentModel;
using Morgana.Contracts;

namespace Alembic.Models;

/// <summary>
/// One voice tag offered to the client: the tag that travels and the adjective they read on it.
/// </summary>
/// <param name="Tag">The tag, recorded on the agent exactly as it is when the client presses the word.</param>
/// <param name="Word">The adjective that says the tag in the client's language.</param>
public sealed record Trait(
    [property: Description("The tag, one of the values listed.")] PersonalityTag Tag,
    [property: Description("The same manner as one ordinary adjective of the client's language, the way they would say it of a person.")] string Word);