using ChatCraft.Domain.Models.Delivery;
using ChatCraft.Domain.Models.Account;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ChatCraft.Infrastructure.Mapping;

public sealed class ContactMap : IEntityTypeConfiguration<Contact>
{
    public void Configure(EntityTypeBuilder<Contact> b)
    {
        b.ToTable("contacts"); b.HasKey(x => x.Id); b.Property(x => x.Id).ValueGeneratedNever();
        b.Property(x => x.Igsid).HasMaxLength(255).IsRequired(); b.HasIndex(x => new { x.AccountId, x.Igsid }).IsUnique();
        b.HasAlternateKey(x => new { x.AccountId, x.Id });
        b.Property(x => x.FirstSeenAtUtc).IsRequired(); b.Property(x => x.LastInteractionAtUtc).IsRequired();
        b.HasOne<InstagramAccount>().WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Cascade);
    }
}
