using System.Text.Json;
using Microsoft.Extensions.AI;

namespace TripWise.AI.Assistant.Tools;

/// <summary>
/// Base of the assistant tools. <see cref="AIFunction"/> is Microsoft.Extensions.AI's "function the model can
/// call" abstraction; Agent Framework takes tools as this type.
/// </summary>
/// <remarks>
/// The tools could also have been produced with <c>AIFunctionFactory.Create(method)</c> (the schema is inferred from the method signature). Here
/// they are hand-written, because: (1) parameter names and formats are a contract shared with the evaluation set
/// (<c>origin_city</c>, <c>time_window</c> ...) and are not left to a schema derived from the signature; (2) with automatic binding, if the model
/// sends a value of the wrong type the call fails with a generic error without ever reaching the tool; here every parameter is validated
/// on the server and an error telling the model what to fix is returned.
/// Adding a new tool (e.g. <c>create_reservation_draft</c> in the second phase): derive from this class, register it in the installer.
/// </remarks>
internal abstract class AssistantTool : AIFunction
{
    private JsonElement? _schema;

    /// <summary>JSON Schema definition of the parameters; sent to the model as is.</summary>
    protected abstract string SchemaJson { get; }

    public override JsonElement JsonSchema => _schema ??= JsonDocument.Parse(SchemaJson).RootElement.Clone();

    /// <summary>Runs the tool. Expected errors (invalid parameter, no record) are returned as <see cref="ToolOutput.Error"/>, not as an exception.</summary>
    public abstract Task<ToolOutput> ExecuteAsync(ToolArguments arguments, CancellationToken cancellationToken);

    // The entry point called by the framework. The returned ToolOutput is recorded in the function middleware in AssistantAgent
    // and only the Json field is given to the model.
    protected sealed override async ValueTask<object?> InvokeCoreAsync(AIFunctionArguments arguments, CancellationToken cancellationToken) =>
        await ExecuteAsync(new ToolArguments(arguments), cancellationToken);
}
