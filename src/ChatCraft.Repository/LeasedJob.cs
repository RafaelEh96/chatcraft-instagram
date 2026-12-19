using ChatCraft.Domain.Models.Job;

namespace ChatCraft.Repository;

public sealed record LeasedJob(QueueJob Job, long LeaseVersion);
