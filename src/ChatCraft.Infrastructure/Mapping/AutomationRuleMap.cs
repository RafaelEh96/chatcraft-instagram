using ChatCraft.Domain.Models.Account;
using ChatCraft.Domain.Models.Automation;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ChatCraft.Infrastructure.Mapping;

public sealed class AutomationRuleMap : IEntityTypeConfiguration<AutomationRule>
{
    public void Configure(EntityTypeBuilder<AutomationRule> builder)
    {
        builder.ToTable("automation_rules"); builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedNever(); builder.Property(x => x.AccountId).IsRequired();
        builder.Property(x => x.CurrentRevision).IsRequired().IsConcurrencyToken(); builder.Property(x => x.Name).HasMaxLength(120).IsRequired();
        builder.Property(x => x.IsEnabled).IsRequired(); builder.Property(x => x.CreatedAtUtc).IsRequired();
        builder.HasAlternateKey(x => new { x.AccountId, x.Id });
        builder.HasOne<InstagramAccount>().WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Cascade);
        builder.HasMany(x => x.Revisions).WithOne(x => x.Rule).HasForeignKey(x => new { x.AccountId, x.RuleId })
            .HasPrincipalKey(x => new { x.AccountId, x.Id }).OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(x => x.Revisions).UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}
