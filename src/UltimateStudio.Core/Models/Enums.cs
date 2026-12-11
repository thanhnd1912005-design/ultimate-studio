namespace UltimateStudio.Core.Models;

public enum IntegrationMode
{
    DirectApi,
    HandoffOnly,
    LocalTool
}

public enum ModelTaskType
{
    ScriptPrompt,
    ImageStoryboard,
    VideoGeneration,
    VoiceTts,
    LocalEditing,
    AiDirector,
    VideoUnderstanding,
    CharacterDesign,
    ImageGeneration,
    ImageEditing,
    VoiceGeneration,
    SpeechRecognition,
    MusicSound,
    TranslationDubbing,
    LocalAi,
    PostProduction
}

public enum ModelRuntimeStatus
{
    Available,
    Discovered,
    AdapterSupported,
    Unconfigured,
    QuotaExhausted,
    Unavailable,
    Deprecated,
    Blocked,
    NotRunLive
}

public enum GoogleAccessChannel
{
    OtherProvider,
    GoogleAiStudioApi,
    GoogleFlowSubscription,
    GoogleCloudVertexAi,
    LocalTool
}

public enum RoutingMode
{
    FreeMode,
    BalancedMode,
    QualityMode
}

public enum ResourceUnitType
{
    Usd,
    ApiToken,
    ApiRequest,
    DailyQuota,
    RateLimit,
    FlowCredit,
    SubscriptionEntitlement,
    LocalCompute,
    Unknown
}

public enum CostSourceType
{
    FreeQuota,
    SubscriptionCredit,
    TrialCredit,
    PaidApi,
    Local,
    Handoff,
    Unknown
}

public enum BudgetMode
{
    Free,
    Economy,
    Balanced,
    Quality
}

public enum JobStatus
{
    Draft,
    Ready,
    Queued,
    Running,
    Waiting,
    Retrying,
    Completed,
    Failed,
    Blocked,
    Cancelled,
    Recovering,
    UnknownSubmission
}

public enum OriginType
{
    ApiGenerated,
    ImportedHandoff,
    ImportedLocal,
    LocalEdited
}

public enum AccountStatus
{
    Ready,
    NoSecret,
    QuotaExhausted,
    Expired,
    Disabled
}

public enum ErrorCategory
{
    None,
    Auth,
    Quota,
    RateLimit,
    Transient,
    UnknownSubmission,
    Policy,
    Unsupported,
    InvalidInput,
    Storage,
    Fatal
}

public enum LedgerEntryType
{
    Reserve,
    Commit,
    Release,
    LimitChange,
    FreeUsage
}

public enum EstimateConfidence
{
    Exact,
    Estimated,
    Unknown
}

public enum WorkflowStageKind
{
    Input,
    Script,
    Characters,
    Storyboard,
    Voice,
    Video,
    AutoEditor,
    Export
}

public enum WorkflowStageStatus
{
    NotStarted,
    Ready,
    Running,
    WaitingApproval,
    WaitingInput,
    Completed,
    Blocked,
    Failed,
    Cancelled
}

public enum WorkflowExecutionMode
{
    Auto,
    Review
}

public enum MediaProductionMethod
{
    RealMotionPreferred,
    HybridGraphicsAllowed,
    MotionClipRequired
}

public enum ScriptSourceMode
{
    Auto,
    GeminiApi,
    Codex,
    Manual
}
