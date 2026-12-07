namespace Starter.SharedKernel;

public interface IIntegrationEvent
{
    static abstract string Subject { get; }

    string OrderingKey { get; }
}
