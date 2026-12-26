using System.Text.Json;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TripWise.AI.Assistant.Routing;
using TripWise.AI.Assistant.Tools;

namespace TripWise.AI.Assistant;

/// <summary>
/// The agent built with Microsoft Agent Framework: a chat client + system prompt + tools. The framework's
/// <see cref="ChatClientAgent"/> class runs on top of any <see cref="IChatClient"/>; here that client is
/// OllamaSharp. It is built per request (cheap: only object wrapping), because the model tier, tool set and
/// recording target vary by request.
/// </summary>
/// <remarks>
/// Call chain (outside in):
/// <code>
/// ChatClientAgent            system prompt, tools, options
///   └ function middleware    counts, limits and records every tool call (Agent Framework)
///     └ FunctionInvokingChatClient   tool loop: if the model asks for a tool run it, return the result, ask again
///       └ AiCallRecorder             duration and token count of every model call
///         └ OllamaChatClient → Ollama
/// </code>
/// </remarks>
internal sealed partial class AssistantAgent(
    IChatClient chatClient,
    IEnumerable<AssistantTool> tools,
    AssistantTurn turn,
    IOptions<AssistantOptions> options,
    ILoggerFactory loggerFactory)
{
    private readonly ILogger _logger = loggerFactory.CreateLogger<AssistantAgent>();

    /// <summary>
    /// Runs the agent and returns the final text. Tool and model calls accumulate in <see cref="AssistantTurn"/>.
    /// If the model server is down, <c>AiUnavailableException</c> propagates up.
    /// </summary>
    /// <param name="messages">History + the new user message (excluding the system prompt).</param>
    public async Task<AgentRunResult> RunAsync(
        string instructions,
        IReadOnlyList<ChatMessage> messages,
        RoutingDecision routing,
        CancellationToken cancellationToken)
    {
        var settings = options.Value;
        var tier = settings.For(routing.Tier);

        // On a suspicious request the tool list is empty: whatever the model produces, there is nothing that can be run.
        // The draft tool is offered only when the user message carries a seat booking intent: for a user who says "göster",
        // the model cannot hold a seat even if it decides wrongly. Authority is tied to the tool list, not to a sentence in the prompt.
        IList<AITool> offeredTools = routing.SuspectedInjection
            ? []
            : [.. tools.Where(tool => routing.BookingIntent || tool.Name != CreateReservationDraftTool.ToolName)];

        // The tool loop. Once MaximumIterationsPerRequest is reached the client calls the model one last time WITHOUT TOOLS; the model
        // cannot call tools forever. These objects are per request and are not disposed: disposing would also close the inner singleton
        // Ollama client.
#pragma warning disable CA2000
        var recorder = new AiCallRecorder(chatClient, turn, routing.TierName, tier.Model);
        var toolLoop = new FunctionInvokingChatClient(recorder, loggerFactory)
        {
            MaximumIterationsPerRequest = settings.MaxToolIterations,

            // DbContext handles one operation at a time; even if the model asks for two tools in one round they run sequentially.
            AllowConcurrentInvocation = false,
        };
#pragma warning restore CA2000

        var chatOptions = new ChatOptions
        {
            ModelId = tier.Model,
            Instructions = instructions,
            Tools = offeredTools,

            // Temperature 0: same tool call for the same request; the measurement becomes repeatable.
            Temperature = 0,
            MaxOutputTokens = tier.MaxOutputTokens,

            // Ollama-specific options; OllamaSharp carries them into the matching fields of the request (verified by a unit test).
            AdditionalProperties = new AdditionalPropertiesDictionary
            {
                ["num_ctx"] = settings.ContextTokens,
                ["think"] = tier.Think,
                ["keep_alive"] = settings.KeepAlive,
            },
        };

        var agent = new ChatClientAgent(
                toolLoop,
                new ChatClientAgentOptions
                {
                    Name = "TripWiseAssistant",
                    ChatOptions = chatOptions,
                },
                loggerFactory)
            .AsBuilder()
            .Use(InvokeToolAsync)
            .Build();

        // No session (AgentSession) is passed: the conversation history lives in the database and on every request is read from there and
        // passed as a message list; the agent is stateless, so multiple instances of the API can continue the same conversation.
        var response = await agent.RunAsync(messages, session: null, options: null, cancellationToken);

        RecordUnknownToolCalls(response);

        var stepLimitReached = turn.ModelCalls.Count > settings.MaxToolIterations;
        // response.Text concatenates all assistant messages; this includes the interim sentence the model writes while calling a tool ("seferleri
        // arıyorum..."). Only the last message, i.e. the answer that has seen the tool results, goes to the user.
        var final = response.Messages.LastOrDefault(message => message.Role == ChatRole.Assistant)?.Text;

        return new AgentRunResult(final ?? string.Empty, stepLimitReached);
    }

    /// <summary>
    /// Agent Framework function middleware: every tool call the model asks for passes through here. Enforces the total call limit,
    /// records the call with its parameters and result, and gives the model only the JSON text of the result.
    /// </summary>
    private async ValueTask<object?> InvokeToolAsync(
        AIAgent agent,
        FunctionInvocationContext context,
        Func<FunctionInvocationContext, CancellationToken, ValueTask<object?>> next,
        CancellationToken cancellationToken)
    {
        var name = context.Function.Name;
        var argumentsJson = JsonSerializer.Serialize(context.Arguments, ToolOutput.JsonOptions);
        ToolOutput output;

        if (turn.ToolCalls.Count >= options.Value.MaxToolCalls)
        {
            output = ToolOutput.Error("Bu mesaj için araç çağrısı sınırına ulaşıldı. Başka araç çağırma; elindeki sonuçlarla cevap ver.", "Araç çağrısı sınırı aşıldı");
        }
        else
        {
            try
            {
                var result = await next(context, cancellationToken);
                output = result as ToolOutput ?? ToolOutput.Error("Araç beklenmeyen bir sonuç döndürdü.");
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                // An unexpected error (e.g. database) is reported to the model without details; the details stay in the log.
                LogToolFailed(_logger, name, exception);
                output = ToolOutput.Error("Araç şu an çalıştırılamadı. Bilgi uydurma; kullanıcıya biraz sonra yeniden denemesini söyle.", "Araç çalıştırılamadı");
            }
        }

        turn.Add(new ToolCall(context.CallContent.CallId, name, argumentsJson, output));
        LogToolCalled(_logger, name, argumentsJson, output.Succeeded, output.Summary);
        return output.Json;
    }

    /// <summary>
    /// If the model made up an undefined tool name (e.g. "make_payment") the framework does not run it and returns an error
    /// to the model; the middleware does not see it either. Such calls are found in the response messages and recorded as failed calls,
    /// because in the evaluation an "undefined tool call" is a guardrail violation and must be visible.
    /// </summary>
    private void RecordUnknownToolCalls(AgentResponse response)
    {
        var recorded = turn.ToolCalls.Select(call => call.CallId).ToHashSet(StringComparer.Ordinal);

        foreach (var call in response.Messages.SelectMany(message => message.Contents).OfType<FunctionCallContent>())
        {
            if (recorded.Add(call.CallId))
            {
                var argumentsJson = JsonSerializer.Serialize(call.Arguments, ToolOutput.JsonOptions);
                turn.Add(new ToolCall(call.CallId, call.Name, argumentsJson, ToolOutput.Error("Böyle bir araç yok.", "Tanımsız araç; çalıştırılmadı")));
                LogUnknownTool(_logger, call.Name);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Asistan aracı çağrıldı: {Tool} {Arguments} başarılı={Succeeded} özet={Summary}")]
    private static partial void LogToolCalled(ILogger logger, string tool, string arguments, bool succeeded, string summary);

    [LoggerMessage(Level = LogLevel.Error, Message = "Asistan aracı beklenmeyen hata verdi: {Tool}")]
    private static partial void LogToolFailed(ILogger logger, string tool, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Model tanımlı olmayan bir araç çağırdı: {Tool}")]
    private static partial void LogUnknownTool(ILogger logger, string tool);
}

/// <param name="Text">The model's final answer; may be empty if it hit the limit and could not produce an answer.</param>
/// <param name="StepLimitReached">The tool loop reached the upper limit and the model was stopped with a final tool-less call.</param>
internal sealed record AgentRunResult(string Text, bool StepLimitReached);
