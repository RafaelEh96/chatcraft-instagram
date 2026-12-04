using ChatCraft.Domain.Models.Tracking;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ChatCraft.Infrastructure.Mapping;

public sealed class TrackedLinkMap : IEntityTypeConfiguration<TrackedLink>, IEntityTypeConfiguration<LinkOpen>
{
    public void Configure(EntityTypeBuilder<TrackedLink> b)
    {
        b.ToTable("tracked_links"); b.HasKey(x => x.Id); b.Property(x => x.Id).ValueGeneratedNever();
        b.Property(x => x.TokenHash).HasMaxLength(64).IsRequired(); b.HasIndex(x => x.TokenHash).IsUnique();
        b.Property(x => x.EncryptedToken).IsRequired(); b.Property(x => x.DestinationUrl).HasMaxLength(2048).IsRequired();
        b.HasIndex(x => x.DeliveryId).IsUnique(); b.Property(x => x.ExpiresAtUtc).IsRequired();
        b.HasOne<ChatCraft.Domain.Models.Delivery.Delivery>().WithMany().HasForeignKey(x => x.DeliveryId).OnDelete(DeleteBehavior.Cascade);
    }
    public void Configure(EntityTypeBuilder<LinkOpen> b)
    {
        b.ToTable("link_opens"); b.HasKey(x => x.Id); b.Property(x => x.Id).ValueGeneratedNever();
        b.Property(x => x.ClientClass).HasMaxLength(40).IsRequired(); b.Property(x => x.OpenedAtUtc).IsRequired();
        b.HasOne<TrackedLink>().WithMany().HasForeignKey(x => x.TrackedLinkId).OnDelete(DeleteBehavior.Cascade);
    }
}
