using System.Text.Json;
using Cadoryx.Agent;
using Cadoryx.Agent.Codex;
using Cadoryx.AI.Contracts;
using Cadoryx.CommandLine;
using Cadoryx.Commands;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Editor;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Services.Platform;
using Cadoryx.ViewModels.Services.Platform.Notifications;
using Cadoryx.ViewModels.Toolboxes;
using Xunit;

namespace Cadoryx.Tests.Agents;

/// <summary>
/// Audit of 2026-12-14: "Undo last AI turn" counted how much the undo stack grew during the turn and undid that many steps, so it undid
/// the user's own later edits, did nothing once the history was full (50 steps) and went past an open editor. It now undoes, by identity,
/// only the steps the turn's tools committed and only while they are on top. A document switch in the middle of a turn no longer saves
/// the turn's half-finished tool call with that document's conversation.
/// </summary>
public sealed class AiTurnUndoTests
{
    [Fact]
    public async Task TheUsersLaterEditIsNeverUndoneInTheAssistantsPlace()
    {
        await using var f = new Fixture();
        await f.AiTurnAsync("EDIT ai-1", "EDIT ai-2");
        await f.UserEditAsync("user");
        Assert.Equal(3, f.Session.UndoNames.Count);
        Assert.True(f.Assistant.UndoLastAiTurnCommand.CanExecute(null));

        await f.Assistant.UndoLastAiTurnCommand.ExecuteAsync(null);
        // Before: two steps were undone, the user's edit and the assistant's second one.
        Assert.Equal("user", f.Session.Snapshot.Name);
        Assert.Equal(3, f.Session.UndoNames.Count);
        Assert.Equal("AiUndoTurnBlocked", f.Assistant.Messages[^1].TextKey);

        // Once the user's own edit is undone the assistant's are on top again and go together.
        await f.Session.UndoAsync();
        await f.Assistant.UndoLastAiTurnCommand.ExecuteAsync(null);
        Assert.Equal("Start", f.Session.Snapshot.Name);
        Assert.Empty(f.Session.UndoNames);
        Assert.Equal("AiUndoTurnDoneFormat", f.Assistant.Messages[^1].TextKey);
        Assert.Equal(2, f.Assistant.Messages[^1].TextArgs.Single());
        Assert.False(f.Assistant.UndoLastAiTurnCommand.CanExecute(null));
    }

    [Fact]
    public async Task AnEditBetweenTheAssistantsStepsKeepsTheEarlierOnes()
    {
        await using var f = new Fixture();
        // The runner edits the document itself between the two tool calls: that step is no tool's, like an edit of the user's.
        await f.AiTurnAsync("EDIT ai-1", "!between", "EDIT ai-2");
        await f.Assistant.UndoLastAiTurnCommand.ExecuteAsync(null);
        Assert.Equal("between", f.Session.Snapshot.Name);
        Assert.Equal(2, f.Session.UndoNames.Count);
        Assert.Equal("AiUndoTurnPartialFormat", f.Assistant.Messages[^1].TextKey);
        Assert.Equal(1, f.Assistant.Messages[^1].TextArgs.Single());
        // The step under the edit stays the assistant's: the button stays and says why it does nothing now.
        Assert.True(f.Assistant.UndoLastAiTurnCommand.CanExecute(null));
        await f.Assistant.UndoLastAiTurnCommand.ExecuteAsync(null);
        Assert.Equal("AiUndoTurnBlocked", f.Assistant.Messages[^1].TextKey);
        Assert.Equal("between", f.Session.Snapshot.Name);
    }

    [Fact]
    public async Task AFullHistoryStillUndoesTheAssistantsSteps()
    {
        await using var f = new Fixture();
        for (int i = 0; i < f.Session.HistoryLimit; i++) await f.UserEditAsync("user-" + i);
        Assert.Equal(f.Session.HistoryLimit, f.Session.UndoNames.Count);
        await f.AiTurnAsync("EDIT ai-1", "EDIT ai-2", "EDIT ai-3");
        // The history stays at its limit: the turn grew it by nothing, and the old count found no step to undo.
        Assert.Equal(f.Session.HistoryLimit, f.Session.UndoNames.Count);
        Assert.True(f.Assistant.UndoLastAiTurnCommand.CanExecute(null));

        await f.Assistant.UndoLastAiTurnCommand.ExecuteAsync(null);
        Assert.Equal("user-" + (f.Session.HistoryLimit - 1), f.Session.Snapshot.Name);
        Assert.Equal(f.Session.HistoryLimit - 3, f.Session.UndoNames.Count);
        Assert.Equal("AiUndoTurnDoneFormat", f.Assistant.Messages[^1].TextKey);
        Assert.Equal(3, f.Assistant.Messages[^1].TextArgs.Single());
    }

    [Fact]
    public async Task AnOpenEditorRefusesTheUndoLikeAnyOtherChange()
    {
        await using var f = new Fixture();
        await f.AiTurnAsync("EDIT ai-1");
        int refused = 0; f.Document.EditRefused += (_, _) => refused++;
        f.Document.IsLockedByEditor = true;
        await f.Assistant.UndoLastAiTurnCommand.ExecuteAsync(null);
        Assert.Equal("ai-1", f.Session.Snapshot.Name);
        Assert.Equal(1, refused);
        Assert.Equal("EditorOpenBlocked", f.Assistant.Messages[^1].TextKey);

        f.Document.IsLockedByEditor = false;
        await f.Assistant.UndoLastAiTurnCommand.ExecuteAsync(null);
        Assert.Equal("Start", f.Session.Snapshot.Name);
    }

    [Fact]
    public async Task StepsUndoneAlreadyAreReportedGone()
    {
        await using var f = new Fixture();
        await f.AiTurnAsync("EDIT ai-1");
        await f.Session.UndoAsync();
        await f.Assistant.UndoLastAiTurnCommand.ExecuteAsync(null);
        Assert.Equal("AiUndoTurnGone", f.Assistant.Messages[^1].TextKey);
        Assert.False(f.Assistant.UndoLastAiTurnCommand.CanExecute(null));
        // Nothing was redone or undone by it.
        Assert.True(f.Session.CanRedo);
        Assert.Equal("Start", f.Session.Snapshot.Name);
    }

    [Fact]
    public async Task ADocumentSwitchInTheMiddleOfAToolCallSavesNoToolCallWithoutItsResult()
    {
        await using var f = new Fixture();
        await using var other = new Fixture.Second(f);
        // The real agent loop: the model asks for a tool, the tool waits until the switch cancels it.
        f.Chat.Completions.Enqueue(() => new AiChatCompletion(null, [f.CommandCall("w", "WAIT")], "test"));
        var sending = f.Send("cad_command first");
        await f.Commands.Waiting.Task.WaitAsync(TimeSpan.FromSeconds(10));
        f.Assistant.Bind(other.Document);
        f.Commands.Resume.TrySetResult();
        await sending.WaitAsync(TimeSpan.FromSeconds(10));

        // Back on the first document: its conversation comes back, without the interrupted turn.
        f.Assistant.Bind(f.Document);
        f.Chat.Completions.Enqueue(() => new AiChatCompletion("ok", [], "test"));
        await f.Send("cad_command second").WaitAsync(TimeSpan.FromSeconds(10));
        var seen = Assert.Single(f.Runner.Conversations.Skip(1));
        var results = seen.Where(m => m.Role == AiChatRole.Tool).Select(m => m.ToolCallId).ToHashSet();
        Assert.All(seen.Where(m => m.ToolCalls is { Count: > 0 }).SelectMany(m => m.ToolCalls!), call => Assert.Contains(call.Id, results));
        // Before: the saved conversation still held the first request and the tool call the switch interrupted.
        Assert.Equal(new[] { "cad_command second" }, seen.Select(m => m.Content));
    }

    private sealed class Fixture : IAsyncDisposable
    {
        internal NoGeometryKernel Kernel { get; } = new();
        internal MemoryAssetStore Assets { get; } = new();
        internal CadDocumentSession Session { get; }
        internal CadDocumentViewModel Document { get; }
        internal SessionCommands Commands { get; }
        internal ScriptedChat Chat { get; } = new();
        internal RecordingRunner Runner { get; }
        internal AiAssistantToolboxViewModel Assistant { get; }

        internal Fixture()
        {
            Session = new(DocumentSnapshot.Create("Start"), Assets, Kernel, new InlineSessionDispatcher());
            Document = new(Session, Kernel, new CadMessageLog());
            Commands = new(Session);
            Runner = new(new AgentRunner(Chat));
            Assistant = new(new Store(), Runner, Chat, new Codex(), Commands, new Icons()) { Model = "test" };
            Assistant.Bind(Document);
        }

        internal AiToolCall CommandCall(string id, string command) => new(id, "cad_command", JsonSerializer.Serialize(new
        {
            command, documentId = Session.Snapshot.Id.ToString(), stateId = Session.Snapshot.StateId.ToString()
        }));

        internal Task Send(string text) { Assistant.UserInput = text; return Assistant.SendCommand.ExecuteAsync(null); }

        /// <summary>One turn whose model asks for the given commands one after another; "!name" is an edit the runner makes itself.</summary>
        internal async Task AiTurnAsync(params string[] commands)
        {
            int index = 0;
            foreach (var command in commands)
            {
                if (command.StartsWith('!'))
                {
                    var name = command[1..];
                    Chat.Completions.Enqueue(() => { Session.ExecuteAsync(Rename(name)).GetAwaiter().GetResult(); return null; });
                    continue;
                }
                var id = "call-" + index++;
                Chat.Completions.Enqueue(() => new AiChatCompletion(null, [CommandCall(id, command)], "test"));
            }
            Chat.Completions.Enqueue(() => new AiChatCompletion("done", [], "test"));
            await Send("use cad_command").WaitAsync(TimeSpan.FromSeconds(10));
        }

        internal Task UserEditAsync(string name) => Session.ExecuteAsync(Rename(name));
        internal static EditDocumentCommand Rename(string name) => new("Rename " + name, d => d with { Name = name });

        public async ValueTask DisposeAsync() { Assistant.Dispose(); Document.Detach(); await Session.DisposeAsync(); }

        internal sealed class Second : IAsyncDisposable
        {
            internal CadDocumentSession Session { get; }
            internal CadDocumentViewModel Document { get; }
            internal Second(Fixture f)
            {
                Session = new(DocumentSnapshot.Create("Other"), f.Assets, f.Kernel, new InlineSessionDispatcher());
                Document = new(Session, f.Kernel, new CadMessageLog());
            }
            public async ValueTask DisposeAsync() { Document.Detach(); await Session.DisposeAsync(); }
        }
    }

    /// <summary>Commands of a test: EDIT renames the document (one undo step), WAIT waits until it is cancelled.</summary>
    private sealed class SessionCommands(CadDocumentSession session) : ICadCommandLineService
    {
        internal TaskCompletionSource Waiting { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        /// <summary>Lets a waiting command go on, on the caller's thread.</summary>
        internal TaskCompletionSource Resume { get; } = new();
        public IReadOnlyList<CadCommandDescriptor> Commands => [];
        public IReadOnlyList<string> Complete(string prefix, int limit = 12) => [];
        public async Task<CadCommandResult> ExecuteAsync(string input, ICadCommandContext? context, CancellationToken cancellationToken = default)
        {
            if (input == "WAIT")
            {
                // As in the window, the cancelled tool goes on after the switch has finished (a later dispatcher turn), not inside it.
                Waiting.TrySetResult(); await Resume.Task;
                cancellationToken.ThrowIfCancellationRequested();
            }
            await session.ExecuteAsync(Fixture.Rename(input["EDIT ".Length..]), cancellationToken);
            return new CadCommandResult(true, "Committed.");
        }
    }

    /// <summary>A model that answers from a queue; an answer that is null makes no reply of its own and takes the next one.</summary>
    private sealed class ScriptedChat : IAiChatClient
    {
        internal Queue<Func<AiChatCompletion?>> Completions { get; } = new();
        public Task<IReadOnlyList<string>> GetModelsAsync(string endpoint, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<string>>(["test"]);
        public Task<AiChatCompletion> CompleteAsync(AiChatRequest request, CancellationToken cancellationToken = default)
        {
            while (Completions.TryDequeue(out var next)) if (next() is { } reply) return Task.FromResult(reply);
            return Task.FromResult(new AiChatCompletion("done", [], "test"));
        }
    }

    /// <summary>Records the conversation each turn starts with (after the user's message), then runs the real agent loop.</summary>
    private sealed class RecordingRunner(IAgentRunner inner) : IAgentRunner
    {
        internal List<AiChatMessage[]> Conversations { get; } = [];
        public Task<AgentRunResult> RunAsync(AgentRunRequest request, Func<AgentRunEvent, ValueTask>? reportEvent = null, CancellationToken cancellationToken = default)
        {
            Conversations.Add([.. request.Conversation.Messages]);
            return inner.RunAsync(request, reportEvent, cancellationToken);
        }
    }

    private sealed class Store : IAiAssistantSettingsStore
    {
        private AiAssistantSettings settings = new();
        public AiAssistantSettings Load() => settings.Clone();
        public void Save(AiAssistantSettings value) => settings = value.Clone();
    }

    private sealed class Codex : ICodexAgentClient
    {
        public Task ResetConversationAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<IReadOnlyList<string>> GetModelsAsync(CodexAgentOptions options, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<string>>([]);
        public Task<CodexAgentRunResult> RunAsync(CodexAgentRunRequest request, Func<AgentRunEvent, ValueTask>? reportEvent = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(new CodexAgentRunResult(null, true));
    }

    private sealed class Icons : IToolboxIconProvider
    { public object ModelTree { get; } = new(); public object Properties { get; } = new(); public object Modeling { get; } = new(); public object Messages { get; } = new(); }

    internal sealed class NoGeometryKernel : IGeometryKernel
    {
        public string Version => "No geometry in AI turn undo tests";
        public bool Supports(GeometryRecipe recipe) => false;
        public Task<GeometryResult> EvaluateAsync(GeometryRecipe recipe, IAssetStore assets, CancellationToken cancellationToken = default) => throw new InvalidOperationException("Unexpected geometry evaluation");
        public Task<LoadedDocument> ImportAsync(string path, IAssetStore assets, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task ExportAsync(DocumentSnapshot snapshot, IAssetStore assets, string path, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<CadExportReport> ExportAsync(DocumentSnapshot snapshot, IAssetStore assets, string path, CadExportOptions options, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
