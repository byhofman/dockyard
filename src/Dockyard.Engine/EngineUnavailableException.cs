using System.Net.Sockets;
using Dockyard.Engine.Transport;

namespace Dockyard.Engine;

public sealed class EngineUnavailableException(DockerEndpoint endpoint, Exception inner)
    : Exception(Describe(endpoint, inner), inner)
{
    public DockerEndpoint Endpoint { get; } = endpoint;

    // What the user can act on, rather than the transport's own words, which name sockets and handlers.
    public static string Describe(DockerEndpoint endpoint, Exception inner)
    {
        for (Exception? e = inner; e is not null; e = e.InnerException)
        {
            switch (e)
            {
                case UnauthorizedAccessException:
                case SocketException { SocketErrorCode: SocketError.AccessDenied }:
                    return $"Dockyard may not connect to the Docker engine at {endpoint.Uri}: your account has no access to it.";
                case SocketException { SocketErrorCode: SocketError.ConnectionRefused or SocketError.AddressNotAvailable or SocketError.AddressFamilyNotSupported }:
                case FileNotFoundException:
                    return $"Nothing answers at {endpoint.Uri}: the Docker engine is not running.";
                case TimeoutException:
                    return $"The Docker engine at {endpoint.Uri} did not answer in time: it is not running, or still starting.";
            }
        }
        return $"The Docker engine at {endpoint.Uri} is not reachable: {inner.Message}";
    }
}
