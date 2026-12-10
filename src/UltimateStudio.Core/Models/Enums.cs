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
    LocalEditing
}

public enum ModelRuntimeStatus
{
    Available,
    Unconfigured,
    QuotaExhausted,
    Unavailable,
    Deprecated,
    Blocked,
    NotRunLive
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
