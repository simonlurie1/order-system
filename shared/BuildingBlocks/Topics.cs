namespace BuildingBlocks;

/// <summary>The Kafka topics. They are created by infra/kafka/create-topics.sh.</summary>
public static class Topics
{
    public const string OrderPlaced = "order.placed";
    public const string InventoryReserved = "inventory.reserved";
    public const string InventoryRejected = "inventory.rejected";
    public const string DeliveryStarted = "delivery.started";

    /// <summary>Messages that kept failing wait here for a person.</summary>
    public const string DeadLetterSuffix = ".dlq";
}
