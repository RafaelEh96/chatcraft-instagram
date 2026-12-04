using ChatCraft.Domain.Models.Automation;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ChatCraft.Infrastructure.Mapping;

public sealed class AutomationRevisionMap : IEntityTypeConfiguration<AutomationRevision>
{
    public void Configure(EntityTypeBuilder<AutomationRevision> builder)
    {
        builder.ToTable("automation_revisions"); builder.HasKey(x => new { x.AccountId, x.RuleId, x.Revision });
        builder.Property(x => x.RuleId).HasColumnName("rule_id"); builder.Property(x => x.AccountId).IsRequired();
        builder.Property<string[]>("_keywords").HasColumnName("keywords").HasColumnType("text[]").IsRequired();
        builder.Property<string[]>("_mediaIds").HasColumnName("media_ids").HasColumnType("text[]").IsRequired();
        builder.Ignore(x => x.Keywords); builder.Ignore(x => x.MediaIds);
        builder.Property(x => x.Revision).IsRequired(); builder.Property(x => x.CreatedAtUtc).IsRequired();
        builder.Property(x => x.InitialMessage).HasMaxLength(1000).IsRequired(); builder.Property(x => x.InitialButtonText).HasMaxLength(20).IsRequired();
        builder.Property(x => x.RequiresFollow).IsRequired(); builder.Property(x => x.FollowPrompt).HasMaxLength(1000).IsRequired();
        builder.Property(x => x.DeliveryMessage).HasMaxLength(1000).IsRequired(); builder.Property(x => x.DestinationUrl).HasMaxLength(2048).IsRequired();
        builder.Property(x => x.ReminderMessage).HasMaxLength(1000).IsRequired(); builder.Property(x => x.ReminderDelayMinutes).IsRequired();
    }
}
