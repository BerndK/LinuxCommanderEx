using LinuxCommanderEx.Core.Configuration;
using LinuxCommanderEx.Core.Infrastructure;
using Terminal.Gui.App;
using Terminal.Gui.Views;

namespace LinuxCommanderEx.Tui.Infrastructure;

/// <summary>
/// Shows an unknown host key and asks the user whether to trust it
/// </summary>
public class HostKeyConfirmation : IHostKeyConfirmation
{
  /// <summary>
  /// The running application. Without it, no key is accepted.
  /// </summary>
  public IApplication? App { get; set; }

  public async Task<bool> ConfirmAsync(RemoteSystemConfig config, HostKey key, CancellationToken cancellationToken)
  {
    if (App is not { } app) return false;

    var answer = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
    await using var registration = cancellationToken.Register(() => answer.TrySetCanceled(cancellationToken));
    app.Invoke(() =>
    {
      if (answer.Task.IsCompleted) return;

      try
      {
        answer.TrySetResult(MessageBox.Query(app, "Unknown Host Key", GetText(config, key), "Trust and Connect", "Cancel") == 0);
      }
      catch (Exception ex)
      {
        answer.TrySetException(ex);
      }
    });
    return await answer.Task.ConfigureAwait(false);
  }

  private static string GetText(RemoteSystemConfig config, HostKey key) =>
    $"First connection to {config.Host}:{config.Port}\n\n" +
    $"{key.Type}\n{key.Fingerprint}\n\n" +
    "To be sure that this is your server, compare it\nwith the output of this command on the server:\n" +
    $"ssh-keygen -lf /etc/ssh/ssh_host_{GetFileType(key.Type)}_key.pub\n\n" +
    "The key is added to ~/.ssh/known_hosts,\nso you are only asked once.";

  private static string GetFileType(string keyType) =>
    keyType.Contains("ed25519") ? "ed25519" : keyType.Contains("ecdsa") ? "ecdsa" : "rsa";
}
