using Microsoft.EntityFrameworkCore;
using Robotics.Domain.Assets;

namespace Robotics.Infrastructure.Persistence;
internal static class RegistryModelV2
{
    public static void Configure(ModelBuilder model)
    {
        RegistryModelV1.Configure(model);
        var asset=model.Entity<AssetRecord>();
        asset.Property(x=>x.LocationId).HasColumnName("location_id").HasColumnType("uuid");
        asset.HasIndex(x=>new {x.OrganizationId,x.WorkspaceId,x.LocationId,x.Id}).HasDatabaseName("ix_assets_location");
    }
}
