using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;

namespace LinuxCommanderEx.Core.Infrastructure
{
  public class NullCommandExecutor : CommandExecutorBase
  {
    public NullCommandExecutor(ILogger<NullCommandExecutor> logger) : base(logger)
    {
    }

    protected override async Task<CommandResult> ExecuteInternalAsync(string command, string? standardInput, CancellationToken cancellationToken)
    {
      return await Task.FromResult(new CommandResult() { ExitCode = -1 });
    }
  }
}
