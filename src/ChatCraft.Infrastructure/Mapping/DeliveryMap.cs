using ChatCraft.Domain.Models.Delivery;
using ChatCraft.Domain.Models.Account;
using ChatCraft.Domain.Models.Automation;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ChatCraft.Infrastructure.Mapping;

public sealed class DeliveryMap : IEntityTypeConfiguration<Delivery>
{
    public void Configure(EntityTypeBuilder<Delivery> b)
    {
        b.ToTable("deliveries"); b.HasKey(x => x.Id); b.Property(x => x.Id).ValueGeneratedNever();
        b.Property(x => x.CommentId).HasMaxLength(255).IsRequired(); b.Property(x => x.MediaId).HasMaxLength(255).IsRequired();
        b.Property(x => x.ExpectedIgsid).HasMaxLength(255);
        b.Property(x => x.RuleRevision).IsRequired(); b.Property(x => x.Status).HasConversion<short>().IsRequired();
        b.Property(x => x.FollowerRecheckCount).IsRequired();
        b.Property(x => x.CommentCreatedAtUtc).IsRequired(); b.HasIndex(x => new { x.AccountId, x.CommentId }).IsUnique();
        b.Property(x => x.InitialMessageAcceptedAtUtc).IsRequired(false);
        b.HasOne(x => x.Contact).WithMany().HasForeignKey(x => new { x.AccountId, x.ContactId })
            .HasPrincipalKey(x => new { x.AccountId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<InstagramAccount>().WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne<AutomationRevision>().WithMany().HasForeignKey(x => new { x.AccountId, x.RuleId, x.RuleRevision })
            .HasPrincipalKey(x => new { x.AccountId, x.RuleId, x.Revision }).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => new { x.AccountId, x.Status });
    }
}
