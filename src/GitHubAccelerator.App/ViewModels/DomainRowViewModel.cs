namespace GitHubAccelerator.App.ViewModels;

public sealed record DomainRowViewModel(
    string Host,
    string AddressText,
    string LatencyText,
    string StateText,
    string StateKind,
    string Message);
