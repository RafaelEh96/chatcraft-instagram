namespace ChatCraft.Web;

public sealed class WorkerOptions
{
    public bool Enabled { get; set; } = true;
    public int PollMilliseconds { get; set; } = 1000;
    public int LeaseSeconds { get; set; } = 60;
}

public sealed class TrackingOptions
{
    public string PublicBaseUrl { get; set; } = "";
}
