using System.Text;
using GitHub.Copilot;

namespace Microsoft.UI.Reactor.Cli.Loc;

/// <summary>
/// The Copilot runtime could not be started. Every batch would fail the same way, so
/// <see cref="TranslateCommand"/> reports it once and stops.
/// </summary>
internal sealed class CopilotRuntimeStartException(Exception inner) : Exception(inner.Message, inner);

/// <summary>
/// Translates strings using the GitHub Copilot SDK, which routes through the user's
/// authenticated GitHub Copilot subscription. Requires the GitHub CLI (`gh`) to be
/// installed and authenticated with a Copilot-enabled account.
/// </summary>
internal sealed class CopilotTranslationProvider : ITranslationProvider
{
    /// <summary>
    /// A fast, low-cost model suited to string translation. Copilot retires models, and a
    /// retired id fails at session.create, so check the retirement history when changing it:
    /// https://docs.github.com/en/copilot/reference/ai-models/supported-models#model-retirement-history
    /// </summary>
    internal const string DefaultModel = "gpt-6-luna";

    public string Name => "GitHub Copilot";

    private readonly string _model;
    private readonly string? _cliPath;

    /// <param name="model">The model to request; defaults to <c>COPILOT_MODEL</c>, then <see cref="DefaultModel"/>.</param>
    /// <param name="cliPath">
    /// A Copilot CLI to launch instead of the runtime bundled with <c>mur</c>
    /// (<see cref="CopilotRuntimeResolution.ExplicitCliPath"/>); <c>null</c> uses the bundled one.
    /// </param>
    public CopilotTranslationProvider(string? model = null, string? cliPath = null)
    {
        _cliPath = cliPath;
        _model = model
            ?? Environment.GetEnvironmentVariable("COPILOT_MODEL")
            ?? DefaultModel;
    }

    public async Task<TranslationResult> TranslateAsync(TranslationBatch batch, CancellationToken ct = default)
    {
        var systemPrompt = TranslationPrompt.BuildSystemPrompt(batch.SourceLocale, batch.TargetLocale);
        var userMessage = TranslationPrompt.BuildUserMessage(batch);
        var fullPrompt = $"{systemPrompt}\n\n{userMessage}";

        var options = new CopilotClientOptions();
        if (_cliPath is not null)
            options.Connection = RuntimeConnection.ForStdio(path: _cliPath);

        await using var client = new CopilotClient(options);
        try
        {
            await client.StartAsync();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new CopilotRuntimeStartException(ex);
        }

        await using var session = await client.CreateSessionAsync(new SessionConfig
        {
            Model = _model,
        });

        var tcs = new TaskCompletionSource<string>();
        var responseBuilder = new StringBuilder();

        session.On<SessionEvent>(evt =>
        {
            switch (evt)
            {
                case AssistantMessageEvent msg:
                    responseBuilder.Append(msg.Data.Content);
                    break;
                case AssistantMessageDeltaEvent delta:
                    responseBuilder.Append(delta.Data.DeltaContent);
                    break;
                case SessionIdleEvent:
                    tcs.TrySetResult(responseBuilder.ToString());
                    break;
                case SessionErrorEvent err:
                    tcs.TrySetException(new InvalidOperationException(
                        $"Copilot error: {err.Data.Message}"));
                    break;
            }
        });

        await session.SendAsync(new MessageOptions
        {
            Prompt = fullPrompt,
        });

        string content;
        var timeoutTask = Task.Delay(TimeSpan.FromMinutes(2));
        if (ct.CanBeCanceled)
        {
            var registration = ct.Register(() => tcs.TrySetCanceled(ct));
            try
            {
                var completed = await Task.WhenAny(tcs.Task, timeoutTask);
                if (completed != tcs.Task)
                    throw new TimeoutException("Translation request timed out after 2 minutes.");
                content = await tcs.Task;
            }
            finally
            {
                await registration.DisposeAsync();
            }
        }
        else
        {
            var completed = await Task.WhenAny(tcs.Task, timeoutTask);
            if (completed != tcs.Task)
                throw new TimeoutException("Translation request timed out after 2 minutes.");
            content = await tcs.Task;
        }

        var expectedKeys = batch.Entries.Select(e => e.Key);
        var translations = TranslationPrompt.ParseResponse(content, expectedKeys);

        var errors = new Dictionary<string, string>();
        foreach (var entry in batch.Entries)
        {
            if (!translations.ContainsKey(entry.Key))
                errors[entry.Key] = "No translation returned by model";
        }

        return new TranslationResult { Translations = translations, Errors = errors };
    }
}
