namespace Dockyard.Dashboard.Tests;

// They change the remembered setting every log starts from, so nothing else runs meanwhile.
[CollectionDefinition(nameof(LogTimestampTests), DisableParallelization = true)]
public sealed class LogTimestampCollection;
