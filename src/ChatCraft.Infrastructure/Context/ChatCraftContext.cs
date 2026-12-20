using ChatCraft.Domain.Models.Account;
using ChatCraft.Domain.Models.Event;
using ChatCraft.Domain.Models.Job;
using ChatCraft.Domain.Models.Automation;
using ChatCraft.Domain.Models.Delivery;
using ChatCraft.Domain.Models.Tracking;
using Microsoft.EntityFrameworkCore;
using System.Reflection;

namespace ChatCraft.Infrastructure.Context;

public class ChatCraftContext(DbContextOptions options) : DbContext(options)
{
    public DbSet<PanelUser> PanelUsers { get; set; }
    public DbSet<Company> Companies { get; set; }
    public DbSet<CompanyMember> CompanyMembers { get; set; }
    public DbSet<CompanyInvite> CompanyInvites { get; set; }
    public DbSet<InstagramAccount> InstagramAccounts { get; set; }
    public DbSet<InstagramCredential> InstagramCredentials { get; set; }
    public DbSet<InboundEvent> InboundEvents { get; set; }
    public DbSet<QueueJob> QueueJobs { get; set; }
    public DbSet<JobAttempt> JobAttempts { get; set; }
    public DbSet<AutomationRule> AutomationRules { get; set; }
    public DbSet<AutomationRevision> AutomationRevisions { get; set; }
    public DbSet<Contact> Contacts { get; set; }
    public DbSet<Delivery> Deliveries { get; set; }
    public DbSet<TrackedLink> TrackedLinks { get; set; }
    public DbSet<LinkOpen> LinkOpens { get; set; }
    public DbSet<OAuthState> OAuthStates { get; set; }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(Assembly.GetExecutingAssembly());
    }
}
