namespace Starter.Shared.Json;

// the two fields of github's latest-release json that update reads
public sealed record ReleaseAsset(string Name, string BrowserDownloadUrl);

public sealed record ReleaseInfo(string TagName, List<ReleaseAsset>? Assets);
