namespace ChatCraft.Repository.Panel;

/// <summary>The company authorized for this panel request.</summary>
public interface IPanelOwner
{
    Guid CompanyId { get; }
}
