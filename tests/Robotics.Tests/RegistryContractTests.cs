using Robotics.Api.Contracts;
using Robotics.Application.Lists;
using Robotics.Domain.Assets;
using Robotics.Domain.Records;
using Robotics.Domain.Registry;
using Xunit;

namespace Robotics.Tests;

public sealed class RegistryContractTests
{
    private static readonly RecordScope Scope = new(Guid.NewGuid(), Guid.NewGuid());
    private static readonly Guid Actor = Guid.NewGuid();
    private static readonly DateTimeOffset Now = DateTimeOffset.UtcNow;

    [Fact]
    public void Restricted_reference_is_a_conflict_without_database_details()
    {
        var error = new Microsoft.EntityFrameworkCore.DbUpdateException("fixture",
            new Npgsql.PostgresException("private constraint detail", "ERROR", "ERROR",
                Npgsql.PostgresErrorCodes.RestrictViolation));
        var problem = RegistryProblems.From(error);
        Assert.Equal(409, problem.Status);
        Assert.DoesNotContain("private constraint detail", problem.Detail ?? "");
    }

    [Fact]
    public void Registry_models_validate_and_preserve_scope()
    {
        var site = new SiteRecord(Guid.NewGuid(), Scope, " S-01 ", "Plant", Actor, Now);
        var asset = new AssetRecord(Guid.NewGuid(), Scope, site.Id, "A-01", "Pump", AssetStatus.Planned, Actor, Now);
        var profile = new EquipmentProfileRecord(Guid.NewGuid(), Scope, asset.Id, 1, "Profile", Actor, Now);
        var edge = new EdgeRecord(Guid.NewGuid(), Scope, site.Id, "E-01", "Gateway", Actor, Now);
        Assert.Equal("S-01", site.Code);
        Assert.Equal(asset.Id, profile.AssetId);
        Assert.Equal(1, profile.Revision);
        Assert.Equal(site.Id, edge.SiteId);
        Assert.Equal(Scope.WorkspaceId, edge.WorkspaceId);
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new EquipmentProfileRecord(Guid.NewGuid(), Scope, asset.Id, 0, "Profile", Actor, Now));
        Assert.Throws<ArgumentException>(() =>
            new EdgeRecord(Guid.NewGuid(), Scope, Guid.Empty, "E-02", "Gateway", Actor, Now));
    }

    [Fact]
    public void Request_contract_parses_only_supported_fields_and_utc_ranges()
    {
        var request = new AssetListRequest
        {
            Page = 2, PageSize = 50, SortBy = "updatedAt", SortDirection = "desc",
            Status = "active", CreatedFrom = "2026-12-01T00:00:00+04:00",
            CreatedToExclusive = "2026-12-02T00:00:00+04:00", CreatedBy = Actor
        };
        var filters = request.Parse();
        Assert.Equal(2, filters.Query.Page);
        Assert.Equal(50, filters.Query.PageSize);
        Assert.True(filters.Query.Descending);
        Assert.Equal(AssetSortField.UpdatedAt, filters.SortBy);
        Assert.Equal(AssetStatus.Active, filters.Status);
        Assert.Equal(TimeSpan.Zero, filters.Query.Audit.Created!.From!.Value.Offset);
        Assert.Equal(Actor, filters.Query.Audit.CreatedBy);
    }

    [Theory]
    [InlineData("1", "asc", "active")]
    [InlineData("name; DROP TABLE assets", "asc", "active")]
    [InlineData("code", "sideways", "active")]
    [InlineData("code", "asc", "1")]
    public void Invalid_sort_or_status_has_structured_validation(string sort, string direction, string status)
    {
        var error = Assert.Throws<ArgumentException>(() =>
            new AssetListRequest { SortBy = sort, SortDirection = direction, Status = status }.Parse());
        var problem = RegistryProblems.From(error);
        Assert.Equal(400, problem.Status);
        Assert.False(string.IsNullOrWhiteSpace(problem.Title));
    }

    [Fact]
    public void List_response_projects_allowed_fields_and_stable_paging_counts()
    {
        var asset = new AssetRecord(Guid.NewGuid(), Scope, Guid.NewGuid(), "A-01", "Pump",
            AssetStatus.Active, Actor, Now);
        var response = AssetListResponse.From(new PageResult<AssetRecord>(new[] { asset }, 1, 25, 1, 12));
        Assert.Equal(12L, response.UnfilteredCount);
        Assert.Equal(1L, response.TotalCount);
        var item = Assert.Single(response.Items);
        Assert.Equal("active", item.Status);
        Assert.Equal(asset.Version, item.Version);
        Assert.Equal(Actor, item.CreatedBy);
        Assert.DoesNotContain("OrganizationId", System.Text.Json.JsonSerializer.Serialize(item));
        Assert.DoesNotContain("WorkspaceId", System.Text.Json.JsonSerializer.Serialize(item));
    }

    [Fact]
    public void Date_without_offset_and_inverted_bounds_are_rejected()
    {
        Assert.Throws<ArgumentException>(() => new AssetListRequest { CreatedFrom = "2026-12-20" }.Parse());
        Assert.Throws<ArgumentException>(() => new AssetListRequest
        { UpdatedFrom = "2026-12-21T00:00:00Z", UpdatedToExclusive = "2026-12-20T00:00:00Z" }.Parse());
        Assert.Equal(409, RegistryProblems.From(new RecordVersionConflictException()).Status);
    }
}
