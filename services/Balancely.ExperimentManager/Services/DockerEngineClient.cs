
using System.Net.Sockets;
using System.Net.Http.Json;
using System.Text.Json;

namespace Balancely.ExperimentManager.Services;

public sealed record DockerEngineInfo(
    string Version,
    string ApiVersion,
    string OperatingSystem,
    string Architecture);

public sealed class DockerEngineClient : IDisposable
{
    private readonly HttpClient _httpClient;

    public DockerEngineClient()
    {
        var handler = new SocketsHttpHandler
        {
            ConnectCallback = async (_, cancellationToken) =>
            {
                var socket = new Socket(
                    AddressFamily.Unix,
                    SocketType.Stream,
                    ProtocolType.Unspecified);

                try
                {
                    await socket.ConnectAsync(
                        new UnixDomainSocketEndPoint("/var/run/docker.sock"),
                        cancellationToken);

                    return new NetworkStream(socket, ownsSocket: true);
                }
                catch
                {
                    socket.Dispose();
                    throw;
                }
            }
        };

        _httpClient = new HttpClient(handler)
        {
            BaseAddress = new Uri("http://docker"),
            Timeout = TimeSpan.FromSeconds(10)
        };
    }

    public async Task<DockerEngineInfo> GetInfoAsync(
        CancellationToken cancellationToken = default)
    {
        using var pingResponse = await _httpClient.GetAsync(
            "/_ping",
            cancellationToken);

        await EnsureSuccessAsync(pingResponse, cancellationToken);

        var ping = await pingResponse.Content.ReadAsStringAsync(
            cancellationToken);

        if (ping != "OK")
        {
            throw new InvalidOperationException(
                "Docker Engine returned an unexpected ping response.");
        }

        using var versionResponse = await _httpClient.GetAsync(
            "/version",
            cancellationToken);

        await EnsureSuccessAsync(versionResponse, cancellationToken);

        await using var stream = await versionResponse.Content
            .ReadAsStreamAsync(cancellationToken);

        using var document = await JsonDocument.ParseAsync(
            stream,
            cancellationToken: cancellationToken);

        var root = document.RootElement;

        return new DockerEngineInfo(
            Version: root.GetProperty("Version").GetString()!,
            ApiVersion: root.GetProperty("ApiVersion").GetString()!,
            OperatingSystem: root.GetProperty("Os").GetString()!,
            Architecture: root.GetProperty("Arch").GetString()!);
    }

    public async Task<string> CreateContainerAsync(
        string name,
        string image,
        IReadOnlyList<string> command,
        IReadOnlyList<string> environment,
        string networkName,
        IReadOnlyDictionary<string, string> labels,
        CancellationToken cancellationToken = default)
    {
        var requestBody = new
        {
            Image = image,
            Cmd = command,
            Env = environment,
            Labels = labels,
            HostConfig = new
            {
                AutoRemove = false,
                Memory = 256L * 1024 * 1024,
                NanoCpus = 1_000_000_000L,
                PidsLimit = 256,
                NetworkMode = networkName,
                RestartPolicy = new
                {
                    Name = "no"
                }
            }
        };

        var url = $"/containers/create?name={Uri.EscapeDataString(name)}";

        using var response = await _httpClient.PostAsJsonAsync(
            url,
            requestBody,
            cancellationToken);

        await EnsureSuccessAsync(response, cancellationToken);

        await using var stream = await response.Content
            .ReadAsStreamAsync(cancellationToken);

        using var document = await JsonDocument.ParseAsync(
            stream,
            cancellationToken: cancellationToken);

        return document.RootElement
            .GetProperty("Id")
            .GetString()!;
    }

    public async Task StartContainerAsync(
        string containerId,
        CancellationToken cancellationToken = default)
    {
        using var response = await _httpClient.PostAsync(
            $"/containers/{Uri.EscapeDataString(containerId)}/start",
            content: null,
            cancellationToken);

        await EnsureSuccessAsync(response, cancellationToken);
    }

    private static async Task EnsureSuccessAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        if (response.IsSuccessStatusCode)
        {
            return;
        }

        var responseBody = await response.Content.ReadAsStringAsync(
            cancellationToken);

        throw new HttpRequestException(
            $"Docker Engine request failed. " +
            $"HTTP {(int)response.StatusCode} ({response.StatusCode}). " +
            $"Response: {responseBody}");
    }

    public void Dispose()
    {
        _httpClient.Dispose();
    }
}
