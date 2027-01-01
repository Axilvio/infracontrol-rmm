namespace CompanyMonitor.InfraControl.Api.Services;

public sealed record PackageStorageStatus(string Root,bool Writable,long FreeBytes,long TotalBytes,long MinFreeBytes,bool HasRequiredFreeSpace,string? Error);

public static class PackageStorageHealth
{
    public static string ResolveRoot(IConfiguration configuration) =>
        Environment.GetEnvironmentVariable("PACKAGE_STORAGE")??configuration["PackageStorage:Path"]??"/data/packages";

    public static PackageStorageStatus Check(IConfiguration configuration)
    {
        var root=ResolveRoot(configuration);
        var minFree=Math.Max(64L*1024*1024,configuration.GetValue<long?>("Health:MinPackageFreeBytes")??512L*1024*1024);
        try
        {
            Directory.CreateDirectory(root);
            var probe=Path.Combine(root,$".health-{Guid.NewGuid():N}.tmp");
            File.WriteAllText(probe,"ok");
            File.Delete(probe);
            var full=Path.GetFullPath(root);
            var drive=DriveInfo.GetDrives()
                .Where(d=>full.StartsWith(d.RootDirectory.FullName,StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(d=>d.RootDirectory.FullName.Length)
                .FirstOrDefault();
            var free=drive?.AvailableFreeSpace??0;
            var total=drive?.TotalSize??0;
            return new PackageStorageStatus(full,true,free,total,minFree,free>=minFree,null);
        }
        catch(Exception ex)
        {
            return new PackageStorageStatus(root,false,0,0,minFree,false,ex.Message);
        }
    }
}
