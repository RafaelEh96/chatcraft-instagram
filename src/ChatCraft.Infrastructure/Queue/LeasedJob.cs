using ChatCraft.Domain.Models.Job;

namespace ChatCraft.Infrastructure.Queue;

public sealed record LeasedJob(QueueJob Job, long LeaseVersion);
