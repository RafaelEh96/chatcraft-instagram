namespace ChatCraft.Application;

public sealed class WorkerOptions
{
    public bool Enabled { get; set; } = true;
    public int PollMilliseconds { get; set; } = 1000;
    public int LeaseSeconds { get; set; } = 60;
}
