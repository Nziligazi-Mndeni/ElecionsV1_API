namespace ElectionsV1.Dtos;

public sealed record VoterLoginRequest(string IdNumber);
public sealed record CastVoteRequest(string CandidateId);
public sealed record StaffRegisterRequest(string Email, string Password, string Role, string? Region);
public sealed record StaffLoginRequest(string Email, string Password);
public sealed record CreateAdminRequest(string Email, string Password);
public sealed record CreateElectionRequest(string Name, DateTimeOffset StartAt, DateTimeOffset EndAt);
public sealed record ElectionStatusRequest(string Status);
public sealed record CreateVoterRequest(string IdNumber, string Region, bool IsRegistered = true);
