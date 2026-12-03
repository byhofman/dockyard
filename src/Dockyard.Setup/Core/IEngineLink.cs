namespace Dockyard.Core;

// What EngineWatch needs of dockyard-host's hold on the Linux engine.
interface IEngineLink
{
    // The pipes are open and the engine is not stopped for being idle.
    bool Attached { get; }

    bool Answers();

    Task<bool> DistroRuns();

    // Opens the pipes when the engine answers; true when they are open.
    Task<bool> Attach();

    // Starts the distro and the engine in it, and opens the pipes: null once it answers, else what went wrong.
    Task<string?> Start();

    void Release();
}
