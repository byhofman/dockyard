namespace Dockyard.Kind;

// One object to make again, as JSON or as a document of a Helm release's manifest. Namespace is where it is created when
// its text does not say. Manager is the field manager that applied it server side, and applies it again: a later
// server-side apply, by Helm 4 or a GitOps controller, then finds its own fields rather than a conflict with kubectl create.
sealed record BackupEntry(RestoreStep Step, string Kind, string? Namespace, string Name, string Content, bool Yaml = false, string? Manager = null)
{
    public string Title => Namespace is null ? $"{Kind} {Name}" : $"{Kind} {Namespace}/{Name}";
}
