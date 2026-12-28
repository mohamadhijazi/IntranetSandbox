namespace Intranet.Worker;

public sealed class WorkerOptions
{
    public const string SectionName = "Worker";
    public const string InProcess = "InProcess";
    public const string Dedicated = "Dedicated";

    public string Mode { get; set; } = InProcess;
}
