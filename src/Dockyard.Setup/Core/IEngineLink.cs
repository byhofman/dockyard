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

    void Release();
}
