using Robust.Shared.Serialization;

namespace Content.Shared._Citadel.Visitors;

[Serializable, NetSerializable]
public enum VisitorOrderUiKey : byte
{
    Key,
}

[Serializable, NetSerializable]
public sealed class VisitorOrderBuiState(bool drinks, List<VisitorOrderEntry> orders, TimeSpan nextPrint) : BoundUserInterfaceState
{
    public bool Drinks { get; } = drinks;
    public List<VisitorOrderEntry> Orders { get; } = orders;
    public TimeSpan NextPrint { get; } = nextPrint;
}

[Serializable, NetSerializable]
public sealed class VisitorOrderEntry(int id, string item, string customer, int price, TimeSpan expires)
{
    public int Id { get; } = id;
    public string Item { get; } = item;
    public string Customer { get; } = customer;
    public int Price { get; } = price;
    public TimeSpan Expires { get; } = expires;
}

[Serializable, NetSerializable]
public sealed class VisitorOrderPrintMessage(int id) : BoundUserInterfaceMessage
{
    public int Id { get; } = id;
}
