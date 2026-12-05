namespace ElectionsV1.Models;

public sealed class Voter
{
    public long Id { get; set; }
    public required string IdNumber { get; set; }
    public bool IsRegistered { get; set; }
    public required string Region { get; set; }
    public long? LastVotedElectionId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}
