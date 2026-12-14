using System.Collections.ObjectModel;
using AvalonDock.Core;
using Cadoryx.Agent;
using Cadoryx.Agent.Codex;
using Cadoryx.AI.Contracts;
using Cadoryx.CommandLine;
using Cadoryx.Db;
using Cadoryx.Editor;
using Cadoryx.Lang.Strings;
using Cadoryx.ViewModels.Services.Platform;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Cadoryx.ViewModels.Toolboxes;

/// <summary>A chat line. Role (User, Assistant, System, Tool, Error) is a key; RoleLabel is what the panel shows. A line made from
/// the resources keeps its key so that it follows a language change.</summary>
public sealed record CadChatEntry(string Role, string Content)
{
    public string RoleLabel => Strings.ResourceManager.GetString("AiRole" + Role, Strings.Culture) ?? Role;
    internal string? TextKey { get; init; }
    internal object[] TextArgs { get; init; } = [];
}
public sealed record CadChatAttachment(string Name, AiChatContentPart ContentPart);

public partial class AiAssistantToolboxViewModel : CadToolboxViewModelBase, IDisposable
{
    private readonly IAiAssistantSettingsStore store;
    private readonly IAgentRunner runner;
    private readonly IAiChatClient lmClient;
    private readonly ICodexAgentClient codex;
    private readonly ICadCommandLineService commands;
    private sealed class SavedDocumentChat(AgentConversation conversation, List<CadChatEntry> messages, List<CadChatAttachment> attachments, CadHistoryAuthor? lastTurn)
    {
        public AgentConversation Conversation { get; } = conversation;
        public List<CadChatEntry> Messages { get; } = messages;
        public List<CadChatAttachment> Attachments { get; } = attachments;
        public CadHistoryAuthor? LastTurn { get; set; } = lastTurn;
        public long LastUsedTick { get; set; } = Environment.TickCount64;
    }
    private readonly Dictionary<DocumentId, SavedDocumentChat> documentChats = [];
    private AgentConversation conversation = new();
    private CadDocumentViewModel? document;
    private CadWorkspaceAuthoring? workspace;
    internal void BindWorkspace(CadWorkspaceAuthoring value) => workspace = value;
    /// <summary>The assistant's CAD tools for an external (MCP) agent: they follow the workspace's active document.</summary>
    internal CadAgentToolset CreateExternalToolset() =>
        new(commands, null, workspace ?? throw new InvalidOperationException("Workspace tools are not initialized."));
    private CancellationTokenSource? running;
    private Task resetTask = Task.CompletedTask;
    private CancellationTokenSource? modelsCancellation;
    private readonly SynchronizationContext? uiContext;
    private int conversationVersion;
    private AiAssistantSettings? settingsDraftBaseline;
    private string[]? settingsDraftModels;
    private bool restoringSettings;
    private Func<string>? statusText;
    private Func<string>? settingsDraftStatusText;
    private static string T(string key) => Strings.ResourceManager.GetString(key, Strings.Culture) ?? key;
    private static CadChatEntry SystemEntry(string key, params object[] args) => new("System", string.Format(T(key), args)) { TextKey = key, TextArgs = args };
    private static CadChatEntry DocumentEntry(CadDocumentViewModel? value) => value is null ? SystemEntry("NoActiveDocument") : SystemEntry("ActiveDocumentFormat", value.Session.Snapshot.Name);
    private string ProviderName => Provider == AiAssistantProvider.Codex ? "Codex" : "LM Studio";
    /// <summary>The status line is kept as the way to make it, so a language change can make it again.</summary>
    private void Status(Func<string> text) { statusText = text; ConnectionStatus = text(); }
    private void Status(string literal) => Status(() => literal);
    [ObservableProperty] private string userInput = "";
    [ObservableProperty] private bool isBusy;
    [ObservableProperty] private string connectionStatus = "";
    [ObservableProperty] private AiAssistantProvider provider;
    [ObservableProperty] private string endpoint = AiAssistantSettings.DefaultEndpoint;
    [ObservableProperty] private string model = "";
    [ObservableProperty] private string codexExecutablePath = "codex";
    [ObservableProperty] private string codexModel = "";
    [ObservableProperty] private string reasoningEffort = "medium";
    [ObservableProperty] private bool enableCadTools = true;
    private CadHistoryAuthor? lastAiTurn;
    /// <summary>
    /// The author the undo steps of the assistant's last turn in this document carry (2026-12-14: tracked by identity, not by how much the
    /// undo stack grew, so the user's own steps are never taken for the assistant's and a full history does not hide them).
    /// </summary>
    private CadHistoryAuthor? LastAiTurn
    {
        get => lastAiTurn;
        set { lastAiTurn = value; UndoLastAiTurnCommand.NotifyCanExecuteChanged(); }
    }
    public bool CanUndoLastAiTurn => !IsBusy && lastAiTurn is not null && document is { IsDetached: false };
    partial void OnIsBusyChanged(bool value)
    {
        UndoLastAiTurnCommand.NotifyCanExecuteChanged();
        CaptureViewportCommand.NotifyCanExecuteChanged();
    }
    public bool CanCaptureViewport => !IsBusy && document is not null && !document.IsDetached;
    public string CaptureViewportLabel => T("AiCaptureViewport");
    public string UndoLastTurnLabel => T("AiUndoLastTurn");
    public Array Providers { get; } = Enum.GetValues<AiAssistantProvider>();
    public IReadOnlyList<string> ReasoningEffortOptions { get; } =
        ["none", "minimal", "low", "medium", "high", "xhigh"];
    public ObservableCollection<string> Models { get; } = [];
    public ObservableCollection<CadChatEntry> Messages { get; } = [];
    public ObservableCollection<CadChatAttachment> Attachments { get; } = [];

    public AiAssistantToolboxViewModel(IAiAssistantSettingsStore store, IAgentRunner runner,
        IAiChatClient lmClient, ICodexAgentClient codex, ICadCommandLineService commands, IToolboxIconProvider icons)
        : base("toolbox.ai-assistant", Strings.ResourceManager.GetString("AiAssistant",Strings.Culture) ?? "AI Assistant",
            DockZone.RightTop, "", false)
    {
        this.store = store; this.runner = runner; this.lmClient = lmClient;
        this.codex = codex; this.commands = commands; Icon = icons.Assistant;
        uiContext = SynchronizationContext.Current;
        var settings = store.Load();
        Provider = settings.Provider; Endpoint = settings.Endpoint; Model = settings.Model;
        CodexExecutablePath = settings.CodexExecutablePath; CodexModel = settings.CodexModel;
        ReasoningEffort = settings.CodexReasoningEffort; EnableCadTools = settings.EnableCadTools;
        Status(ProviderName);
        Messages.Add(SystemEntry("AiWelcome"));
    }

    public void Bind(CadDocumentViewModel? value)
    {
        if (ReferenceEquals(document, value)) return;
        if (workspace?.IsTransitioning == true)
        {
            document = value;
            Messages.Add(DocumentEntry(value));
            CaptureViewportCommand.NotifyCanExecuteChanged();
            UndoLastAiTurnCommand.NotifyCanExecuteChanged();
            return;
        }
        // Preserve the outgoing document's conversation so switching tabs does not wipe chat history.
        if (document is not null && !document.IsDetached)
        {
            var outgoingId = document.Session.Snapshot.Id;
            documentChats[outgoingId] = new SavedDocumentChat(conversation, [.. Messages], [.. Attachments], LastAiTurn);
            if (documentChats.Count > 16)
            {
                var oldest = documentChats.OrderBy(pair => pair.Value.LastUsedTick).First().Key;
                if (oldest != outgoingId) documentChats.Remove(oldest);
            }
        }
        else if (document is not null)
        {
            documentChats.Remove(document.Session.Snapshot.Id);
        }
        running?.Cancel();
        conversationVersion++;
        document = value;
        resetTask = codex.ResetConversationAsync();
        Status(() => Strings.Ready);
        Attachments.Clear();
        Messages.Clear();
        if (value is not null && !value.IsDetached && documentChats.TryGetValue(value.Session.Snapshot.Id, out var saved))
        {
            saved.LastUsedTick = Environment.TickCount64;
            conversation = saved.Conversation;
            foreach (var entry in saved.Messages) Messages.Add(entry);
            foreach (var attachment in saved.Attachments) Attachments.Add(attachment);
            LastAiTurn = saved.LastTurn;
        }
        else
        {
            conversation = new AgentConversation();
            LastAiTurn = null;
            Messages.Add(DocumentEntry(value));
        }
        CaptureViewportCommand.NotifyCanExecuteChanged();
        UndoLastAiTurnCommand.NotifyCanExecuteChanged();
    }

    partial void OnProviderChanged(AiAssistantProvider value)
    {
        modelsCancellation?.Cancel();
        Models.Clear();
        if (settingsDraftBaseline is not null || restoringSettings) return;
        conversationVersion++; conversation = new AgentConversation();
        if (codex is not null) resetTask = codex.ResetConversationAsync();
        Status(ProviderName);
    }

    public void BeginSettingsEdit()
    {
        if (settingsDraftBaseline is not null) return;
        settingsDraftBaseline = CurrentSettings();
        settingsDraftStatusText = statusText;
        settingsDraftModels = Models.ToArray();
    }

    public void CancelSettingsEdit()
    {
        if (settingsDraftBaseline is not { } baseline) return;
        modelsCancellation?.Cancel();
        restoringSettings = true;
        try
        {
            ApplySettings(baseline);
            Models.Clear();
            foreach (var modelName in settingsDraftModels ?? []) Models.Add(modelName);
            Status(settingsDraftStatusText ?? (() => ""));
        }
        finally
        {
            restoringSettings = false;
            settingsDraftBaseline = null;
            settingsDraftStatusText = null;
            settingsDraftModels = null;
        }
    }

    [RelayCommand]
    private void SaveSettings() => TrySaveSettings();

    public bool TrySaveSettings()
    {
        if (IsBusy) return false;
        try
        {
            var settings = CurrentSettings(); store.Save(settings);
            var baseline = settingsDraftBaseline;
            if (baseline is not null && (baseline.Provider != settings.Provider ||
                !string.Equals(baseline.Endpoint, settings.Endpoint, StringComparison.Ordinal) ||
                !string.Equals(baseline.Model, settings.Model, StringComparison.Ordinal) ||
                !string.Equals(baseline.CodexModel, settings.CodexModel, StringComparison.Ordinal) ||
                !string.Equals(baseline.CodexExecutablePath, settings.CodexExecutablePath, StringComparison.Ordinal)))
            {
                conversationVersion++;
                conversation = new AgentConversation();
                resetTask = codex.ResetConversationAsync();
                Messages.Clear();
                Messages.Add(SystemEntry("AiConnectionChanged"));
            }
            settingsDraftBaseline = null;
            settingsDraftStatusText = null;
            settingsDraftModels = null;
            var configured = ProviderName; Status(() => string.Format(T("AiStatusConfiguredFormat"), configured));
            return true;
        }
        catch (Exception e) { Status(() => T("AiStatusError")); Messages.Add(new CadChatEntry("Error", CadMessageText.Of(e))); return false; }
    }
    private void ApplySettings(AiAssistantSettings settings)
    {
        Provider = settings.Provider; Endpoint = settings.Endpoint; Model = settings.Model;
        CodexExecutablePath = settings.CodexExecutablePath; CodexModel = settings.CodexModel;
        ReasoningEffort = settings.CodexReasoningEffort; EnableCadTools = settings.EnableCadTools;
    }

    [RelayCommand]
    private async Task LoadModelsAsync()
    {
        if (IsBusy) return;
        var cancellation = new CancellationTokenSource();
        modelsCancellation = cancellation;
        var requestedProvider = Provider;
        IsBusy = true; Status(() => T("AiStatusLoadingModels"));
        try
        {
            var settings = CurrentSettings();
            var available = Provider == AiAssistantProvider.Codex
                ? await codex.GetModelsAsync(Options(settings), cancellation.Token)
                : await lmClient.GetModelsAsync(settings.Endpoint, cancellation.Token);
            cancellation.Token.ThrowIfCancellationRequested();
            if (requestedProvider != Provider) return;
            Models.Clear(); foreach (var name in available) Models.Add(name);
            int count = available.Count; Status(() => string.Format(T("AiModelCountFormat"), count));
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        catch (Exception e)
        {
            if (!cancellation.IsCancellationRequested)
            {
                Status(CadMessageText.Of(e));
                Messages.Add(new CadChatEntry("Error", CadMessageText.Of(e)));
            }
        }
        finally
        {
            if (ReferenceEquals(modelsCancellation, cancellation)) modelsCancellation = null;
            cancellation.Dispose();
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void Stop() => running?.Cancel();
    public bool AddAttachment(CadChatAttachment attachment)
    {
        if (IsBusy || Attachments.Count >= 5 || attachment.Name.Length == 0) return false;
        Attachments.Add(attachment);
        return true;
    }
    public void ReportAttachmentError(string message) => Messages.Add(new CadChatEntry("Error", message));
    [RelayCommand]
    private void RemoveAttachment(CadChatAttachment? attachment)
    {
        if (!IsBusy && attachment is not null) Attachments.Remove(attachment);
    }
    [RelayCommand]
    private void ClearConversation()
    {
        if (IsBusy) return;
        conversationVersion++; conversation = new AgentConversation(); Messages.Clear(); Attachments.Clear();
        LastAiTurn = null;
        if (document is not null) documentChats.Remove(document.Session.Snapshot.Id);
        resetTask = codex.ResetConversationAsync();
    }

    [RelayCommand(CanExecute = nameof(CanCaptureViewport))]
    private void CaptureViewport()
    {
        if (IsBusy || document is null || document.IsDetached) return;
        string temp = Path.Combine(Path.GetTempPath(), "cadoryx-ai-view-" + Guid.NewGuid().ToString("N") + ".png");
        try
        {
            if (!document.SaveViewImage(temp) || !File.Exists(temp))
            {
                ReportAttachmentError(Strings.ViewImageUnavailable);
                return;
            }
            var bytes = File.ReadAllBytes(temp);
            if (bytes.Length == 0 || bytes.Length > 8_000_000)
            {
                ReportAttachmentError(T("AiViewportCaptureSizeOutOfRange"));
                return;
            }
            var name = $"viewport-{DateTime.Now:HHmmss}.png";
            var part = AiChatContentPart.Image($"data:image/png;base64,{Convert.ToBase64String(bytes)}");
            if (!AddAttachment(new CadChatAttachment(name, part)))
                ReportAttachmentError(Strings.AiAttachmentLimitBusy);
        }
        catch (Exception e) { ReportAttachmentError(CadMessageText.Of(e)); }
        finally { try { if (File.Exists(temp)) File.Delete(temp); } catch { } }
    }

    [RelayCommand(CanExecute = nameof(CanUndoLastAiTurn))]
    private async Task UndoLastAiTurnAsync()
    {
        if (!CanUndoLastAiTurn || document is not { } target || lastAiTurn is not { } turn) return;
        // While an editor works on the document nothing else changes it, undo included; the main window says why and shows the editor.
        if (target.RefuseEdit()) { Messages.Add(SystemEntry("EditorOpenBlocked")); return; }
        var session = target.Session;
        if (!session.HasUndoStepsBy(turn)) { LastAiTurn = null; Messages.Add(SystemEntry("AiUndoTurnGone")); return; }
        // Only the assistant's steps that are still on top are taken back: the user's own later steps are never undone in its place.
        if (session.CountUndoStepsOnTop(turn) == 0) { Messages.Add(SystemEntry("AiUndoTurnBlocked")); return; }
        int undone = 0;
        IsBusy = true;
        try
        {
            while (await session.UndoStepByAsync(turn)) undone++;
            bool rest = session.HasUndoStepsBy(turn);
            if (!rest) LastAiTurn = null;
            Messages.Add(SystemEntry(rest ? "AiUndoTurnPartialFormat" : "AiUndoTurnDoneFormat", undone));
        }
        catch (Exception e) { Messages.Add(new CadChatEntry("Error", CadMessageText.Of(e))); }
        finally { IsBusy = false; }
    }

    [RelayCommand]
    private async Task SendAsync()
    {
        if (IsBusy || string.IsNullOrWhiteSpace(UserInput) && Attachments.Count == 0) return;
        var settings = CurrentSettings();
        if (settings.Provider == AiAssistantProvider.LmStudio && string.IsNullOrWhiteSpace(settings.Model))
        {
            Status(() => T("AiSelectLmStudioModel"));
            return;
        }
        try { store.Save(settings); }
        catch (Exception e)
        {
            Status(() => T("AiStatusError"));
            Messages.Add(new CadChatEntry("Error", CadMessageText.Of(e)));
            return;
        }
        var prompt = string.IsNullOrWhiteSpace(UserInput) ? T("AiAnalyzeAttachments") : UserInput.Trim();
        var files = Attachments.ToArray();
        var contentParts = new List<AiChatContentPart> { AiChatContentPart.TextPart(prompt) };
        contentParts.AddRange(files.Select(x => x.ContentPart));
        UserInput = ""; Attachments.Clear();
        var selectedDocument = document;
        var requestVersion = conversationVersion;
        // The turn keeps its own conversation: a document switch saves this one away mid-turn, and an interrupted turn is rolled back in it.
        var turnConversation = conversation;
        int conversationBaseline = turnConversation.Messages.Count;
        // Every undo step this turn's tools commit carries this author.
        var turn = new CadHistoryAuthor();
        Messages.Add(new CadChatEntry("User", files.Length == 0 ? prompt :
            $"{prompt}\n{string.Join(", ", files.Select(x => x.Name))}"));
        running = new CancellationTokenSource(); IsBusy = true; Status(() => T("AiStatusThinking"));
        try
        {
            await resetTask;
            var toolset = settings.EnableCadTools ? new CadAgentToolset(commands, selectedDocument, workspace, turn) : null;
            var context = selectedDocument is null || selectedDocument.IsDetached ? "No active document." :
                $"Active document: {selectedDocument.Session.Snapshot.Name}; bodies: {selectedDocument.Session.Snapshot.Bodies.Count}; selected: {selectedDocument.Selection.Items.Length}.";
            if (settings.Provider == AiAssistantProvider.Codex)
            {
                var result = await codex.RunAsync(new CodexAgentRunRequest(prompt, context, Options(settings), toolset, contentParts),
                    entry => ReportAsync(entry, requestVersion), running.Token);
                if (result.ResponseWasEmpty && requestVersion == conversationVersion)
                    Messages.Add(SystemEntry("AiNoText"));
            }
            else
            {
                turnConversation.AddUser(prompt, contentParts);
                var result = await runner.RunAsync(new AgentRunRequest(settings.Endpoint, settings.Model,
                    "You are Cadoryx's 3D CAD assistant. Use CAD tools to inspect the current document before stating its contents. Only claim an edit succeeded after a tool confirms it. " + context,
                    prompt, turnConversation, settings.ContextWindowTokens, settings.Temperature, toolset),
                    entry => ReportAsync(entry, requestVersion), running.Token);
                if (result.ResponseWasEmpty && requestVersion == conversationVersion)
                    Messages.Add(SystemEntry("AiNoText"));
            }
            if (requestVersion == conversationVersion) Status(() => Strings.Ready);
        }
        catch (OperationCanceledException)
        {
            if (requestVersion == conversationVersion) Status(() => T("AiStatusStopped"));
            // Preserve completed prior turns; only roll back the interrupted turn. This is also done when a document switch interrupted
            // it: the conversation saved for that document then keeps no tool calls without their results.
            turnConversation.TruncateTo(conversationBaseline);
        }
        catch (Exception e)
        {
            if (requestVersion == conversationVersion)
            {
                Status(() => T("AiStatusError"));
                Messages.Add(new CadChatEntry("Error", CadMessageText.Of(e)));
            }
            // Preserve completed prior turns so transient network/provider errors don't wipe context.
            turnConversation.TruncateTo(conversationBaseline);
        }
        finally
        {
            // The turn's steps are in the document it started in (whose chat a switch may have saved away) or, after a workspace tool
            // made another document active, in the one shown now. A turn that changed nothing leaves the last one that did.
            if (document is { IsDetached: false } shown && shown.Session.HasUndoStepsBy(turn)) LastAiTurn = turn;
            if (selectedDocument is { IsDetached: false } && !ReferenceEquals(selectedDocument, document) && selectedDocument.Session.HasUndoStepsBy(turn) &&
                documentChats.TryGetValue(selectedDocument.Session.Snapshot.Id, out var saved)) saved.LastTurn = turn;
            running?.Dispose(); running = null; IsBusy = false;
        }
    }

    private ValueTask ReportAsync(AgentRunEvent entry, int version)
    {
        if (version != conversationVersion) return ValueTask.CompletedTask;
        if (entry.Kind == AgentRunEventKind.ToolStarting && !string.IsNullOrWhiteSpace(entry.ToolName))
        {
            string toolLabel = entry.ToolName;
            void UpdateStatus() { if (version == conversationVersion) Status(() => $"{toolLabel}…"); }
            if (uiContext is null || ReferenceEquals(SynchronizationContext.Current, uiContext)) UpdateStatus();
            else uiContext.Post(_ => UpdateStatus(), null);
            return ValueTask.CompletedTask;
        }
        string? content = entry.Kind switch
        {
            AgentRunEventKind.AssistantMessage => entry.Content,
            AgentRunEventKind.ToolResult => $"{entry.ToolName}: {entry.Content}",
            AgentRunEventKind.ContextReduced => T("AiContextReduced"),
            AgentRunEventKind.EmptyResponseRetry => Strings.AiEmptyResponseRetry,
            AgentRunEventKind.TruncatedResponseRetry => Strings.AiTruncatedResponseRetry,
            _ => null
        };
        if (!string.IsNullOrWhiteSpace(content))
        {
            void Add()
            {
                if (version != conversationVersion) return;
                if (entry.Kind == AgentRunEventKind.ToolResult) Status(() => T("AiStatusThinking"));
                Messages.Add(new CadChatEntry(entry.Kind == AgentRunEventKind.ToolResult ? "Tool" : entry.Kind is AgentRunEventKind.EmptyResponseRetry or AgentRunEventKind.TruncatedResponseRetry ? "System" : "Assistant", content));
                while (Messages.Count > 200) Messages.RemoveAt(0);
            }
            if (uiContext is null || ReferenceEquals(SynchronizationContext.Current, uiContext)) Add();
            else uiContext.Post(_ => Add(), null);
        }
        return ValueTask.CompletedTask;
    }

    private AiAssistantSettings CurrentSettings()
    {
        var settings = store.Load();
        settings.Provider = Provider; settings.Endpoint = Endpoint; settings.Model = Model;
        settings.CodexExecutablePath = CodexExecutablePath; settings.CodexModel = CodexModel;
        settings.CodexReasoningEffort = ReasoningEffort; settings.EnableCadTools = EnableCadTools;
        settings.Normalize(); return settings;
    }
    private CodexAgentOptions Options(AiAssistantSettings settings) => new(
        settings.CodexExecutablePath, settings.CodexModel, settings.CodexReasoningEffort,
        settings.CodexServiceTier, document?.Session.FilePath is { } path ? Path.GetDirectoryName(path)! : Environment.CurrentDirectory,
        settings.ContextWindowTokens);
    /// <summary>The header, the status line, the role names and the lines made from the resources follow a language change.</summary>
    public void RefreshLanguage()
    {
        Retitle(T("AiAssistant"));
        OnPropertyChanged(nameof(CaptureViewportLabel)); OnPropertyChanged(nameof(UndoLastTurnLabel));
        if (statusText is { } status) ConnectionStatus = status();
        for (int i = 0; i < Messages.Count; i++)
            Messages[i] = Messages[i] is { TextKey: { } key } entry ? entry with { Content = string.Format(T(key), entry.TextArgs) } : Messages[i] with { };
    }
    public void Dispose() { running?.Cancel(); running?.Dispose(); modelsCancellation?.Cancel(); }
}
