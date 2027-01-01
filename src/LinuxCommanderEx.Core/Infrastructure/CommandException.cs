namespace LinuxCommanderEx.Core.Infrastructure;

/// <summary>
/// A command on the managed system has failed. The message can be shown to the user.
/// </summary>
/// <param name="message">What has failed, and the reason</param>
/// <param name="result">The complete result of the command</param>
public class CommandException(string message, CommandResult result) : Exception(message)
{
  public CommandResult Result { get; } = result;
}
