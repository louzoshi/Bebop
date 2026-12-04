namespace TrustFinance.App.Services;

/// <summary>
/// What the app found about its data folder at startup, shown as a banner when a folder from
/// before the rename is in use or sits unused next to the current one. Null message: all good.
/// </summary>
public sealed record DataFolderNotice(string? Message);
