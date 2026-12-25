// Copyright (c) Mythetech. Licensed under the MIT License.
using Hermes;

namespace IntegrationTestApp.TestScenarios;

/// <summary>Proves that a call to the UI thread is not held back until a page that sends many messages falls silent.</summary>
public static class BusyPageProbe
{
    private const int Messages = 4000;
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(60);

    private const string Page =
        """
        <!DOCTYPE html><html><body>Busy page<script>
            external.receiveMessage(count => {
                for (let i = 0; i < count; i++)
                    external.sendMessage('work');
            });
            external.sendMessage('ready');
        </script></body></html>
        """;

    /// <summary>Null when the call ran before the page's last message was handled.</summary>
    public static async Task<string?> RunAsync(HermesWindow mainWindow)
    {
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var busy = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var handled = 0;
        HermesWindow? window = null;

        mainWindow.Invoke(() =>
        {
            window = new HermesWindow().SetTitle("Hermes busy page probe").SetSize(400, 300).LoadHtml(Page).OnWebMessage(message =>
            {
                if (message == "ready")
                {
                    ready.TrySetResult();
                    return;
                }

                Thread.Sleep(TimeSpan.FromMilliseconds(1));
                if (++handled == 100)
                    busy.TrySetResult();
            });
            window.Show();
        });

        try
        {
            await ready.Task.WaitAsync(Wait);
            mainWindow.Invoke(() => window!.SendMessage(Messages.ToString()));
            await busy.Task.WaitAsync(Wait);

            var handledBefore = Messages;
            mainWindow.Invoke(() => handledBefore = handled);
            return handledBefore < Messages ? null : "the call waited until every message from the page was handled";
        }
        finally
        {
            mainWindow.Invoke(window!.Dispose);
        }
    }
}
