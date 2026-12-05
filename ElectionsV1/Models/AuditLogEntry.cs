namespace ElectionsV1.Models;

public sealed class AuditLogEntry
{
    public long Id { get; set; }
    public required string ActorType { get; set; }
    public long? ActorId { get; set; }
    public required string Action { get; set; }
    public required string Metadata { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}
