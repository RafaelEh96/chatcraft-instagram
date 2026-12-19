namespace ChatCraft.Application.Panel;

public interface IOperatorSession
{
    Task<bool> IsActiveAsync();
}

public sealed class PanelOperationException(string message) : Exception(message);
