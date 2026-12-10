namespace UltimateStudio.Core.Models;

public enum IntegrationMode
{
    DirectApi,
    HandoffOnly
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
    ImportedLocal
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
    LimitChange
}

public enum EstimateConfidence
{
    Exact,
    Estimated,
    Unknown
}
