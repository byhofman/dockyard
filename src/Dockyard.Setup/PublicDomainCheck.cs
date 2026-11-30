namespace Dockyard.Setup;

// Whether a domain to declare has a zone in public DNS: null when nobody answered. Warning says what that means here.
public sealed record PublicDomainCheck(bool? Exists, string? Warning);
