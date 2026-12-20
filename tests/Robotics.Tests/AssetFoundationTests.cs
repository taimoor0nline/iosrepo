#nullable enable annotations
using Robotics.Application.Lists;
using Robotics.Domain.Assets;
using Robotics.Domain.Records;
using Xunit;

namespace Robotics.Tests;

public sealed class AssetFoundationTests
{
    private static readonly Guid Actor = Guid.NewGuid();
    private static readonly DateTimeOffset Now = new(2026, 12, 20, 8, 0, 0, TimeSpan.Zero);
    private static readonly RecordScope Scope = new(Guid.NewGuid(), Guid.NewGuid());
    private static readonly Guid SiteId = Guid.NewGuid();

    private static AssetRecord Create(string code, string name, RecordScope? scope = null,
        DateTimeOffset? time = null, AssetStatus status = AssetStatus.Planned) =>
        new(Guid.NewGuid(), scope ?? Scope, SiteId, code, name, status, Actor, time ?? Now);

    [Fact]
    public void Creation_normalizes_input_and_records_immutable_audit()
    {
        var asset = Create("  P-101  ", " Pump ", time: Now.ToOffset(TimeSpan.FromHours(4)));
        Assert.Equal("P-101", asset.Code);
        Assert.Equal("Pump", asset.Name);
        Assert.Equal(Scope.OrganizationId, asset.OrganizationId);
        Assert.Equal(Scope.WorkspaceId, asset.WorkspaceId);
        Assert.Equal(Actor, asset.CreatedBy);
        Assert.Equal(Actor, asset.UpdatedBy);
        Assert.Equal(Now, asset.CreatedAt);
        Assert.Equal(TimeSpan.Zero, asset.CreatedAt.Offset);
        Assert.Equal(asset.CreatedAt, asset.UpdatedAt);
        Assert.NotEqual(Guid.Empty, asset.Version);
    }

    [Fact]
    public void Successful_change_updates_audit_and_rejects_stale_edit()
    {
        var asset = Create("P-101", "Pump");
        var previous = asset.Version;
        var editor = Guid.NewGuid();
        asset.UpdateDetails("Pump A", AssetStatus.Active, editor, Now.AddMinutes(1), previous);

        Assert.Equal("Pump A", asset.Name);
        Assert.Equal(AssetStatus.Active, asset.Status);
        Assert.Equal(Actor, asset.CreatedBy);
        Assert.Equal(Now, asset.CreatedAt);
        Assert.Equal(editor, asset.UpdatedBy);
        Assert.Equal(Now.AddMinutes(1), asset.UpdatedAt);
        Assert.NotEqual(previous, asset.Version);
        Assert.Throws<RecordVersionConflictException>(() =>
            asset.UpdateDetails("Pump B", AssetStatus.Inactive, editor, Now.AddMinutes(2), previous));
        Assert.Equal("Pump A", asset.Name);
    }

    [Fact]
    public void Invalid_update_does_not_change_record_or_audit()
    {
        var asset = Create("P-101", "Pump");
        var version = asset.Version;
        Assert.Throws<ArgumentException>(() =>
            asset.UpdateDetails(" ", AssetStatus.Active, Actor, Now.AddMinutes(1), version));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            asset.UpdateDetails("New", AssetStatus.Active, Actor, Now.AddSeconds(-1), version));
        Assert.Equal("Pump", asset.Name);
        Assert.Equal(version, asset.Version);
        Assert.Equal(Now, asset.UpdatedAt);
    }

    [Fact]
    public void Scope_filters_counts_and_pages_before_sorting()
    {
        var rows = Enumerable.Range(1, 14)
            .Select(i => Create($"P-{i:00}", i == 14 ? "Motor" : "Pump")).ToList();
        rows.Add(Create("P-00", "Pump", new RecordScope(Scope.OrganizationId, Guid.NewGuid())));
        rows.Add(Create("P-00", "Pump", new RecordScope(Guid.NewGuid(), Scope.WorkspaceId)));
        var list = AssetLists.Prepare(rows.AsQueryable(), Scope,
            new ListQuery(page: 2, pageSize: 10, search: "Pump"), AssetSortField.Code);

        Assert.Equal(14, list.Scoped.Count());
        Assert.Equal(13, list.Filtered.Count());
        Assert.Equal(new[] { "P-11", "P-12", "P-13" }, list.Items.Select(x => x.Code).ToArray());
    }

    [Fact]
    public void Audit_date_ranges_are_independent_and_end_exclusive()
    {
        var first = Create("P-01", "Pump", time: Now);
        var second = Create("P-02", "Pump", time: Now.AddDays(1));
        var editor = Guid.NewGuid();
        first.UpdateDetails("Updated", AssetStatus.Active, editor, Now.AddDays(2), first.Version);
        second.UpdateDetails("Updated", AssetStatus.Active, editor, Now.AddDays(2), second.Version);

        var list = AssetLists.Prepare(new[] { first, second }.AsQueryable(), Scope,
            new ListQuery(audit: new AuditFilter(
                created: new DateRange(Now, Now.AddDays(1)),
                updated: new DateRange(Now.AddDays(2), Now.AddDays(3)),
                createdBy: Actor, updatedBy: editor)), AssetSortField.CreatedAt);
        Assert.Same(first, Assert.Single(list.Items));
    }

    [Fact]
    public void Sort_uses_stable_id_tie_break_and_status_filter()
    {
        var a = Create("A", "Same", status: AssetStatus.Active);
        var b = Create("B", "Same", status: AssetStatus.Active);
        var inactive = Create("C", "Same", status: AssetStatus.Inactive);
        var list = AssetLists.Prepare(new[] { b, inactive, a }.AsQueryable(), Scope,
            new ListQuery(descending: true), AssetSortField.Name, AssetStatus.Active);
        Assert.Equal(new[] { a.Id, b.Id }.OrderBy(x => x).ToArray(),
            list.Items.Select(x => x.Id).ToArray());
        Assert.Equal(3, list.Scoped.Count());
    }

    [Theory]
    [InlineData(0, 25)]
    [InlineData(-1, 25)]
    [InlineData(1, 1000)]
    [InlineData(int.MaxValue, 100)]
    public void Invalid_pagination_is_rejected(int page, int pageSize) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new ListQuery(page, pageSize));

    [Fact]
    public void Invalid_filters_are_rejected()
    {
        Assert.Throws<ArgumentException>(() => new DateRange(Now, Now));
        Assert.Throws<ArgumentException>(() => new DateRange(Now.AddDays(1), Now));
        Assert.Throws<ArgumentException>(() => new ListQuery(search: new string('a', 101)));
        Assert.Throws<ArgumentException>(() => new AuditFilter(createdBy: Guid.Empty));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            AssetLists.Prepare(Array.Empty<AssetRecord>().AsQueryable(), Scope, new ListQuery(),
                (AssetSortField)999));
    }

    [Fact]
    public void Invalid_scope_and_asset_model_are_rejected()
    {
        Assert.Throws<ArgumentException>(() => new RecordScope(Guid.Empty, Guid.NewGuid()));
        Assert.Throws<ArgumentException>(() => Create("", "Pump"));
        Assert.Throws<ArgumentOutOfRangeException>(() => Create("P-101", "Pump",
            status: (AssetStatus)999));
    }
}
