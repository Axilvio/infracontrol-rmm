using System.Data.Common;
using CompanyMonitor.InfraControl.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace CompanyMonitor.InfraControl.Api.Services;

/// <summary>
/// PostgreSQL session advisory lease used to serialize singleton background-worker
/// cycles across multiple API replicas. The lease is tied to the current database
/// connection and is always explicitly released before the connection returns to the pool.
/// </summary>
public sealed class WorkerLease : IAsyncDisposable
{
    readonly AppDbContext db;
    readonly long key;
    bool acquired;
    bool openedHere;

    WorkerLease(AppDbContext db,long key) { this.db=db;this.key=key; }

    public static async Task<WorkerLease?> TryAcquireAsync(AppDbContext db,long key,CancellationToken ct)
    {
        var lease=new WorkerLease(db,key);
        try
        {
            var connection=db.Database.GetDbConnection();
            if(connection.State!=System.Data.ConnectionState.Open)
            {
                await db.Database.OpenConnectionAsync(ct);
                lease.openedHere=true;
            }
            await using var command=connection.CreateCommand();
            command.CommandText="SELECT pg_try_advisory_lock(@key)";
            Add(command,"@key",key);
            lease.acquired=(bool)(await command.ExecuteScalarAsync(ct)??false);
            if(!lease.acquired)
            {
                if(lease.openedHere)await db.Database.CloseConnectionAsync();
                return null;
            }
            return lease;
        }
        catch
        {
            if(lease.openedHere)
            {
                try{await db.Database.CloseConnectionAsync();}catch{}
            }
            throw;
        }
    }

    public async ValueTask DisposeAsync()
    {
        if(!acquired)return;
        try
        {
            var connection=db.Database.GetDbConnection();
            if(connection.State==System.Data.ConnectionState.Open)
            {
                await using var command=connection.CreateCommand();
                command.CommandText="SELECT pg_advisory_unlock(@key)";
                Add(command,"@key",key);
                await command.ExecuteScalarAsync(CancellationToken.None);
            }
        }
        finally
        {
            acquired=false;
            if(openedHere)
            {
                try{await db.Database.CloseConnectionAsync();}catch{}
            }
        }
    }

    static void Add(DbCommand command,string name,object value)
    {
        var parameter=command.CreateParameter();
        parameter.ParameterName=name;
        parameter.Value=value;
        command.Parameters.Add(parameter);
    }
}

public static class WorkerLeaseKeys
{
    // ASCII-ish CMIC prefixes, kept distinct from the schema migrator advisory key.
    public const long Presence = 0x434D4943505201;
    public const long Alerts = 0x434D4943414C02;
    public const long Automation = 0x434D4943415503;
    public const long Retention = 0x434D4943524504;
    public const long CommandRecovery = 0x434D4943435205;
    public const long Notifications = 0x434D49434E4F06;
}
