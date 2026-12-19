 
namespace ProcVault.Core
{
     public  interface  ICatalogReader
    {
        Task<IReadOnlyList<DbObject>> ReadAsync(CancellationToken ct = default);
    }
}
