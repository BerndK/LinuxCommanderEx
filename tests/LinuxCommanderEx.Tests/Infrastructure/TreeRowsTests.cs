using FluentAssertions;
using LinuxCommanderEx.Core.Infrastructure;
using NUnit.Framework;

namespace LinuxCommanderEx.Tests.Infrastructure;

[TestFixture]
public class TreeRowsTests
{
  private sealed record Node(string Name, int Size, params Node[] Children);

  private static readonly Node Pool = new("pool", 5, new Node("vm10", 2), new Node("vm9", 3));
  private static readonly Node Disk = new("sda", 9, new Node("meta", 1, Pool), new Node("data", 8, Pool));
  private static readonly Node Usb = new("sdb", 1);

  private readonly List<string> _loaded = [];
  private TreeRows<Node> _tree = null!;

  [SetUp]
  public void SetUp()
  {
    _loaded.Clear();
    _tree = new TreeRows<Node>(n => n.Name, n =>
    {
      _loaded.Add(n.Name);
      return n.Children;
    }, n => n.Children.Length > 0);
    _tree.SetRoots([Disk, Usb]);
  }

  [Test]
  public void GetRows_ExpandsOnlyFirstOccurrence()
  {
    Show(_tree.GetRows()).Should().Equal(
      "▾ sda",
      "├─▾ meta",
      "│ └─▾ pool",
      "│   ├── vm10",
      "│   └── vm9",
      "└─▾ data",
      "  └─▸ pool",
      "  sdb");
  }

  [Test]
  public void GetRows_RepeatedItems_HaveDifferentKeysAndMatchingMarkers()
  {
    var rows = _tree.GetRows();

    rows.Select(r => r.Key).Should().OnlyHaveUniqueItems();
    rows.Where(r => r.CanExpand).Should().OnlyContain(r => r.Prefix[r.MarkerOffset] == (r.IsExpanded ? '▾' : '▸'));
  }

  [Test]
  public void GetRows_Sorted_KeepsStructureAndFirstOccurrence()
  {
    Show(_tree.GetRows(n => n.Size, isDescending: true)).Should().Equal(
      "▾ sda",
      "├─▾ data",
      "│ └─▸ pool",
      "└─▾ meta",
      "  └─▾ pool",
      "    ├── vm9",
      "    └── vm10",
      "  sdb");
  }

  [Test]
  public void SetExpanded_IsKeptWhenItemsAreReplaced()
  {
    var row = _tree.GetRows().Single(r => r.Item.Name == "meta");
    _tree.SetExpanded(row.Key, false);

    _tree.SetRoots([Disk with { Size = 10 }]);

    _tree.GetRows().Single(r => r.Key == row.Key).IsExpanded.Should().BeFalse();
  }

  [Test]
  public void CollapsedItem_DoesNotLoadChildren()
  {
    _tree.SetAllExpanded(false);
    _loaded.Clear();

    Show(_tree.GetRows()).Should().Equal("▸ sda", "  sdb");
    _loaded.Should().BeEmpty();
  }

  [Test]
  public void SetAllExpanded_AlsoExpandsRepeatedItems()
  {
    _tree.SetAllExpanded(true);

    _tree.GetRows().Count(r => r.Item.Name == "vm9").Should().Be(2);
  }

  private static IEnumerable<string> Show(IEnumerable<TreeRow<Node>> rows) => rows.Select(r => r.Prefix + r.Item.Name);
}
