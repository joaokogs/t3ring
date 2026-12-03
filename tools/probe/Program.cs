using System.Text.Json.Nodes;
using Loupedeck.T3RingsPlugin;

if (args.Length < 2)
{
    Console.WriteLine("usage: probe <pair-link> <read|new-thread|archive|git-at> [arg] | probe x settings [pair-link]");
    return 1;
}

try
{
    if (args[1] == "settings")
    {
        var dataDir = Path.Combine(Path.GetTempPath(), "t3rings-settings-probe");
        if (Directory.Exists(dataDir))
        {
            Directory.Delete(dataDir, recursive: true);
        }

        Directory.CreateDirectory(dataDir);
        var host = new ProbeHost(T3Settings.Load(dataDir));
        using var server = new SettingsServer();
        var pageUrl = server.Start(host);
        Console.WriteLine($"page: {pageUrl}");
        using var http = new HttpClient();
        var page = await http.GetStringAsync(pageUrl);
        Console.WriteLine($"GET / {(page.Contains("T3 Code pair link") ? "ok" : "unexpected")}");

        if (args.Length > 2)
        {
            var request = new HttpRequestMessage(HttpMethod.Post, pageUrl + "pair")
            {
                Content = new FormUrlEncodedContent(new Dictionary<string, string> { ["link"] = args[2] }),
            };
            request.Headers.Add("Origin", new Uri(pageUrl).GetLeftPart(UriPartial.Authority));
            var response = await http.SendAsync(request);
            var body = await response.Content.ReadAsStringAsync();
            Console.WriteLine($"POST /pair {response.StatusCode}: {(body.Contains("Paired") ? "paired" : body.Contains("failed") ? "failed" : "unexpected")}");
            Console.WriteLine($"saved: {host.Settings.HasToken} usable={host.Settings.IsUsable} label={host.Settings.Label}");
        }

        return 0;
    }

    if (args[1] == "save" && args.Length > 2)
    {
        var (redeemed, redeemedScopes) = await T3Pairing.RedeemAsync(args[0], CancellationToken.None);
        var target = T3Settings.Load(args[2]);
        target.Url = redeemed.Url;
        target.Token = redeemed.Token;
        target.EnvironmentId = redeemed.EnvironmentId;
        target.Label = redeemed.Label;
        target.ExpiresAt = redeemed.ExpiresAt;
        target.Save();
        Console.WriteLine($"saved {target.Label} at {target.Url} usable={target.IsUsable} scopes={string.Join(' ', redeemedScopes)}");
        return 0;
    }

    if (args[1] == "stored")
    {
        var stored = T3Settings.Load(args[0]);
        Console.WriteLine($"stored: {stored.Label} at {stored.Url} usable={stored.IsUsable}");
        await using var storedClient = await T3Client.ConnectAsync(stored, CancellationToken.None);
        var storedShell = T3Shell.Parse(await storedClient.ReadShellSnapshotAsync(CancellationToken.None));
        var storedSelected = storedShell.Selected();
        Console.WriteLine(storedSelected == null ? "connected, no thread selected" : $"connected, selected: {storedSelected.Title}");
        return 0;
    }

    if (args[1] == "desktop-new")
    {
        Console.WriteLine(T3Desktop.NewThread());
        return 0;
    }

    var (settings, scopes) = await T3Pairing.RedeemAsync(args[0], CancellationToken.None);
    Console.WriteLine($"paired: {settings.Label} at {settings.Url} (#{settings.EnvironmentId})");
    Console.WriteLine($"scopes: {string.Join(' ', scopes)}");

    await using var client = await T3Client.ConnectAsync(settings, CancellationToken.None);
    var shell = T3Shell.Parse(await client.ReadShellSnapshotAsync(CancellationToken.None));
    var selected = shell.Selected();
    Console.WriteLine(selected == null ? "no thread selected" : $"selected: {selected.Title} [{selected.Id}] project={selected.ProjectId} branch={selected.Branch} worktree={selected.WorktreePath}");

    if (args[1] == "read")
    {
        var config = await client.RequestAsync("server.getConfig", new JsonObject(), CancellationToken.None);
        Console.WriteLine($"default model: {config?["settings"]?["defaultModelSelection"]?.ToJsonString() ?? "(none)"}");
        Console.WriteLine($"runtime mode: {config?["settings"]?["defaultRuntimeMode"]?.GetValue<string>() ?? "(none)"}");
        Console.WriteLine($"providers: {(config?["providers"] as JsonArray)?.Count ?? 0}");

        if (selected != null)
        {
            var project = shell.ProjectOf(selected.ProjectId);
            var cwd = string.IsNullOrWhiteSpace(selected.WorktreePath) ? project?.WorkspaceRoot : selected.WorktreePath;
            var status = await client.RequestAsync("vcs.refreshStatus", new JsonObject { ["cwd"] = cwd }, CancellationToken.None);
            Console.WriteLine($"cwd: {cwd}");
            Console.WriteLine($"status: {status?.ToJsonString()}");
        }
    }

    if (args[1] == "archive" && args.Length > 2)
    {
        await client.RequestAsync("orchestration.dispatchCommand", new JsonObject
        {
            ["type"] = "thread.archive",
            ["commandId"] = Guid.NewGuid().ToString(),
            ["threadId"] = args[2],
        }, CancellationToken.None);
        Console.WriteLine($"archived {args[2]}");
    }

    if (args[1] == "git-action" && args.Length > 2)
    {
        try
        {
            Console.WriteLine(await T3Actions.GitAsync(settings, args[2], CancellationToken.None));
        }
        catch (T3Exception ex)
        {
            Console.WriteLine($"expected failure: {ex.Message}");
        }
    }

    if (args[1] == "git-at" && args.Length > 3)    {
        var status = await client.RequestAsync("vcs.refreshStatus", new JsonObject { ["cwd"] = args[2] }, CancellationToken.None);
        Console.WriteLine($"status: {status?.ToJsonString()}");
        await client.StreamAsync("git.runStackedAction", new JsonObject
        {
            ["actionId"] = Guid.NewGuid().ToString(),
            ["cwd"] = args[2],
            ["action"] = args[3],
        }, value => Console.WriteLine($"event: {value?.ToJsonString()}"), CancellationToken.None);
        Console.WriteLine("action done");
    }

    return 0;
}
catch (Exception ex)
{
    Console.WriteLine($"FAILED: {ex.GetType().Name}: {ex.Message} (inner: {ex.InnerException?.Message})");
    return 2;
}

internal sealed class ProbeHost : ISettingsHost
{
    public ProbeHost(T3Settings settings) => this.Settings = settings;

    public T3Settings Settings { get; }

    public void EnsurePairedStatus()
    {
    }
}
