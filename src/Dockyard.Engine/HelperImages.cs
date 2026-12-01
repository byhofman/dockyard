namespace Dockyard.Engine;

// Images Dockyard's own containers run.
public static class HelperImages
{
    // Pinned by digest; the forwarder and dockyard-nfs share it.
    public const string Alpine = "alpine:3.22@sha256:49340b346798875b5592e5d420241f2f9cfba5f47e62ebb1446a1b34734e898f";
    // The empty image a volume holder is made from, one tag per holder; never imported into another engine.
    public const string EmptyRepository = "dockyard-empty";
}
