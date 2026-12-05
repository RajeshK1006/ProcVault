using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace ProcVault.Core
{
     public  interface  ICatalogReader
    {
        Task<IReadOnlyList<DbObject>> ReadAsync(CancellationToken ct = default);
    }
}
