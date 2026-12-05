namespace ElectionsV1.Models;

public sealed class Vote
{
    public long Id { get; set; }
    public long ElectionId { get; set; }
    public long VoterId { get; set; }
    public required string CandidateId { get; set; }
    public required string Region { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}
