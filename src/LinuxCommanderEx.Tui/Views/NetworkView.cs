using System.Globalization;
using LinuxCommanderEx.Core.Features.Network;
using LinuxCommanderEx.Tui.Infrastructure;
using Microsoft.Extensions.Logging;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace LinuxCommanderEx.Tui.Views;

/// <summary>
/// Shows the interfaces, routes, open ports and name servers, and tests connections from the managed system
/// </summary>
public class NetworkView : TabbedManagementView
{
  private readonly INetworkService _service;
  private readonly ScenarioNavigator _navigator;
  private readonly ListTable<NetworkInterface> _interfaceTable;
  private readonly ListTable<NetworkRoute> _routeTable;
  private readonly ListTable<OpenPort> _portTable;
  private readonly ReadOnlyTextView _dnsView;
  private string _lastHost = string.Empty;

  public NetworkView(INetworkService service, ScenarioNavigator navigator, ILogger<NetworkView> logger) : base("Network", logger)
  {
    _service = service;
    _navigator = navigator;

    var interfaceTab = AddTab("_Interfaces", ("_Details", ShowInterfaceAsync), ("_Ping", PingAsync), ("_Lookup", LookupAsync));
    _interfaceTable = new ListTable<NetworkInterface>("Interfaces", i => i.Name, new()
    {
      {"Name", i => i.Name},
      {"State", i => i.State},
      {"IPv4", i => FormatFirst(i.IPv4)},
      {"IPv6", i => FormatFirst(i.IPv6)},
      {"Received", i => new ByteSize(i.ReceivedBytes)},
      {"Sent", i => new ByteSize(i.SentBytes)},
      {"MAC Address", i => i.MacAddress},
      {"MTU", i => i.Mtu}
    }) {Width = Dim.Fill(), Height = Dim.Fill()};
    AddTable(_interfaceTable, ShowInterfaceAsync, interfaceTab);

    var routeTab = AddTab("R_outes", ("_Ping", PingAsync), ("_Lookup", LookupAsync));
    _routeTable = new ListTable<NetworkRoute>("Routes", r => r.ToString(), new()
    {
      {"Destination", r => r.Destination},
      {"Gateway", r => r.Gateway},
      {"Interface", r => r.Interface},
      {"Metric", r => r.Metric},
      {"Source", r => r.Source},
      {"Protocol", r => r.Protocol},
      {"IP", r => r.IsIPv6 ? "v6" : "v4"}
    }) {Width = Dim.Fill(), Height = Dim.Fill()};
    AddTable(_routeTable, PingAsync, routeTab);

    var portTab = AddTab("Open Por_ts", ("Show Pro_cess", ShowProcessAsync), ("_Ping", PingAsync), ("_Lookup", LookupAsync));
    _portTable = new ListTable<OpenPort>("Open Ports", p => p.ToString(), new()
    {
      {"Port", p => p.Port},
      {"Protocol", p => p.Protocol},
      {"Address", p => p.Address},
      {"Reachable", p => p.IsLocalOnly ? "only local" : "network"},
      {"Process", p => p.Process.Length > 0 ? p.Process : "(unknown)"},
      {"PID", p => p.Pid is { } pid ? pid : ""}
    }) {Width = Dim.Fill(), Height = Dim.Fill()};
    AddTable(_portTable, ShowProcessAsync, portTab);

    var dnsTab = AddTab("D_NS", ("_Lookup", LookupAsync), ("_Ping", PingAsync));
    _dnsView = new ReadOnlyTextView {Width = Dim.Fill(), Height = Dim.Fill()};
    dnsTab.Add(_dnsView);

    AddRefreshButton();
  }

  protected override async Task<string> LoadAsync(CancellationToken cancellationToken)
  {
    var state = await _service.GetStateAsync(cancellationToken);
    cancellationToken.ThrowIfCancellationRequested();

    _interfaceTable.SetItems(state.Interfaces);
    _routeTable.SetItems(state.Routes);
    _portTable.SetItems(state.Ports);
    _dnsView.Text = $"Name servers:   {FormatList(state.Dns.Servers)}\nSearch domains: {FormatList(state.Dns.SearchDomains)}\n\n{state.Dns.Details}";

    var gateway = state.Routes.FirstOrDefault(r => r is { Destination: "default", Gateway.Length: > 0 })?.Gateway ?? "none";
    return $"{state.Interfaces.Count(i => i.State == "UP")} of {state.Interfaces.Count} interfaces up, gateway {gateway}, "
           + $"{state.Ports.Count(p => !p.IsLocalOnly)} ports open to the network";
  }

  private static string FormatList(IReadOnlyList<string> items) => items.Count > 0 ? string.Join(", ", items) : "none";

  private static string FormatFirst(IReadOnlyList<string> addresses) =>
    addresses.Count > 1 ? $"{addresses[0]} +{addresses.Count - 1}" : addresses.FirstOrDefault() ?? "";

  private Task ShowInterfaceAsync()
  {
    if (_interfaceTable.SelectedItem is not { } item) return Task.CompletedTask;

    var lines = new List<string>
    {
      $"State:       {item.State}",
      $"MAC address: {item.MacAddress}",
      string.Create(CultureInfo.InvariantCulture, $"MTU:         {item.Mtu}"),
      $"Received:    {new ByteSize(item.ReceivedBytes)}",
      $"Sent:        {new ByteSize(item.SentBytes)}",
      "",
      "Addresses:"
    };
    lines.AddRange(item.IPv4.Concat(item.IPv6).DefaultIfEmpty("none").Select(a => $"  {a}"));
    return ShowTextAsync("Loading...", _ => Task.FromResult(string.Join('\n', lines)), $"Interface {item.Name}");
  }

  private Task ShowProcessAsync()
  {
    if (_portTable.SelectedItem is not { } port) return Task.CompletedTask;

    if (port.Pid is { } pid)
      _navigator.Open(ScenarioIds.Processes, pid.ToString(CultureInfo.InvariantCulture));
    else
      ShowMessage("Open Ports", "The process is not known. It may belong to the kernel,\nor root is needed to see it.");
    return Task.CompletedTask;
  }

  private async Task PingAsync()
  {
    // The gateway of the selected route is a good first test
    var suggestion = _routeTable is { HasFocus: true, SelectedItem.Gateway: { Length: > 0 } gateway } ? gateway : null;
    if (AskForHost("Ping", "_Ping", suggestion) is { } host)
      await ShowTextAsync($"Sending packets to {host}...", token => _service.PingAsync(host, token), $"Ping {host}");
  }

  private async Task LookupAsync()
  {
    if (AskForHost("Lookup", "_Lookup", null) is { } host)
      await ShowTextAsync($"Looking up {host}...", token => _service.LookupAsync(host, token), $"Lookup {host}");
  }

  private string? AskForHost(string title, string confirmText, string? suggestion)
  {
    TextField? field = null;
    using var dialog = new FormDialog(title, confirmText, validate: () => NetworkService.ValidateHost(field!.Text.Trim()));
    field = dialog.AddTextField("Host:", suggestion ?? _lastHost);
    dialog.AddHint("Enter a name or an address. The managed system runs the test.");
    return dialog.Run(this.App!) ? _lastHost = field.Text.Trim() : null;
  }
}
