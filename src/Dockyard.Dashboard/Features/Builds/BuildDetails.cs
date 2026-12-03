namespace Dockyard.Dashboard.Features.Builds;

sealed record BuildDetails(string? Context, string? Dockerfile, string? Error);
