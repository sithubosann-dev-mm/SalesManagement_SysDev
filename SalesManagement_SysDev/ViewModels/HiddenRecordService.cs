using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;

namespace SalesManagement_SysDev
{
    internal sealed record HiddenRecord(string Category, int Id, string Name, string? Reason);

    internal static class HiddenRecordService
    {
        private const int DeletedFlag = 3;

        private sealed record Category(string Name, Type EntityType, string FlagProperty, int HiddenFlag,
            Func<SalesManagementContext, int?, IQueryable<HiddenRecord>> Query);

        private static readonly Category[] Categories =
        {
            new("顧客管理", typeof(MClient), nameof(MClient.ClFlag), 2,
                (db, id) => db.MClients.AsNoTracking()
                    .Where(row => row.ClFlag == 2 && (!id.HasValue || row.ClId == id))
                    .OrderByDescending(row => row.ClId)
                    .Select(row => new HiddenRecord("顧客管理", row.ClId, row.ClName, row.ClHidden))),
            new("商品管理", typeof(MProduct), nameof(MProduct.PrFlag), 2,
                (db, id) => db.MProducts.AsNoTracking()
                    .Where(row => row.PrFlag == 2 && (!id.HasValue || row.PrId == id))
                    .OrderByDescending(row => row.PrId)
                    .Select(row => new HiddenRecord("商品管理", row.PrId, row.PrName, row.PrHidden))),
            new("在庫管理", typeof(TStock), nameof(TStock.StFlag), 2,
                (db, id) => db.TStocks.AsNoTracking()
                    .Where(row => row.StFlag == 2 && (!id.HasValue || row.StId == id))
                    .OrderByDescending(row => row.StId)
                    .Select(row => new HiddenRecord("在庫管理", row.StId, row.Pr.PrName, row.StHidden))),
            new("社員管理", typeof(MEmployee), nameof(MEmployee.EmFlag), 2,
                (db, id) => db.MEmployees.AsNoTracking()
                    .Where(row => row.EmFlag == 2 && (!id.HasValue || row.EmId == id))
                    .OrderByDescending(row => row.EmId)
                    .Select(row => new HiddenRecord("社員管理", row.EmId, row.EmName, row.EmHidden))),
            new("受注管理", typeof(TOrder), nameof(TOrder.OrFlag), 2,
                (db, id) => db.TOrders.AsNoTracking()
                    .Where(row => row.OrFlag == 2 && (!id.HasValue || row.OrId == id))
                    .OrderByDescending(row => row.OrId)
                    .Select(row => new HiddenRecord("受注管理", row.OrId, row.Cl.ClName, row.OrHidden))),
            new("注文管理", typeof(TChumon), nameof(TChumon.ChFlag), 2,
                (db, id) => db.TChumons.AsNoTracking()
                    .Where(row => row.ChFlag == 2 && (!id.HasValue || row.ChId == id))
                    .OrderByDescending(row => row.ChId)
                    .Select(row => new HiddenRecord("注文管理", row.ChId, row.Cl.ClName, row.ChHidden))),
            new("出庫管理", typeof(TSyukko), nameof(TSyukko.SyFlag), 2,
                (db, id) => db.TSyukkos.AsNoTracking()
                    .Where(row => row.SyFlag == 2 && (!id.HasValue || row.SyId == id))
                    .OrderByDescending(row => row.SyId)
                    .Select(row => new HiddenRecord("出庫管理", row.SyId, row.Cl.ClName, row.SyHidden))),
            new("入荷管理", typeof(TArrival), nameof(TArrival.ArFlag), 1,
                (db, id) => db.TArrivals.AsNoTracking()
                    .Where(row => row.ArFlag == 1 && (!id.HasValue || row.ArId == id))
                    .OrderByDescending(row => row.ArId)
                    .Select(row => new HiddenRecord("入荷管理", row.ArId, row.Cl.ClName, row.ArHidden))),
            new("出荷管理", typeof(TShipment), nameof(TShipment.ShFlag), 1,
                (db, id) => db.TShipments.AsNoTracking()
                    .Where(row => row.ShFlag == 1 && (!id.HasValue || row.ShId == id))
                    .OrderByDescending(row => row.ShId)
                    .Select(row => new HiddenRecord("出荷管理", row.ShId, row.Cl.ClName, row.ShHidden))),
            new("売上管理", typeof(TSale), nameof(TSale.SaFlag), 1,
                (db, id) => db.TSales.AsNoTracking()
                    .Where(row => row.SaFlag == 1 && (!id.HasValue || row.SaId == id))
                    .OrderByDescending(row => row.SaId)
                    .Select(row => new HiddenRecord("売上管理", row.SaId, row.Cl.ClName, row.SaHidden))),
            new("発注管理", typeof(THattyu), nameof(THattyu.HaFlag), 2,
                (db, id) => db.THattyus.AsNoTracking()
                    .Where(row => row.HaFlag == 2 && (!id.HasValue || row.HaId == id))
                    .OrderByDescending(row => row.HaId)
                    .Select(row => new HiddenRecord("発注管理", row.HaId, row.Ma.MaName, row.HaHidden))),
            new("入庫管理", typeof(TWarehousing), nameof(TWarehousing.WaFlag), 2,
                (db, id) => db.TWarehousings.AsNoTracking()
                    .Where(row => row.WaFlag == 2 && (!id.HasValue || row.WaId == id))
                    .OrderByDescending(row => row.WaId)
                    .Select(row => new HiddenRecord("入庫管理", row.WaId, row.Ha.Ma.MaName, row.WaHidden)))
        };

        public static string NormalizeRole(string? name) => name?.Trim() switch
        {
            "管理者" => "管理者",
            "営業" or "営業担当" => "営業担当",
            "物流" or "物流担当" => "物流担当",
            _ => ""
        };

        public static bool CanAccess(string role, string category) => role switch
        {
            "管理者" => Categories.Any(item => item.Name == category),
            "営業担当" => category is "顧客管理" or "受注管理" or "注文管理" or "入荷管理" or "出荷管理" or "売上管理",
            "物流担当" => category is "商品管理" or "在庫管理" or "出庫管理" or "発注管理" or "入庫管理",
            _ => false
        };

        private static async Task<string> GetRoleAsync(SalesManagementContext db, int employeeId)
        {
            var name = await db.MEmployees.AsNoTracking().Where(employee =>
                employee.EmId == employeeId && employee.EmFlag == 0)
                .Select(employee => employee.Po.PoName).SingleOrDefaultAsync();
            string role = NormalizeRole(name);
            if (role.Length == 0)
                throw new InvalidOperationException("利用できる社員・役職ではありません。再ログインしてください。");
            return role;
        }

        public static async Task<(string Role, IReadOnlyList<HiddenRecord> Records)> SearchAsync(
            int employeeId, string? category, int? id)
        {
            using var db = new SalesManagementContext();
            string role = await GetRoleAsync(db, employeeId);
            if (category != null && !CanAccess(role, category))
                return (role, Array.Empty<HiddenRecord>());

            var records = new List<HiddenRecord>();
            foreach (var item in Categories.Where(item => CanAccess(role, item.Name) &&
                         (category == null || item.Name == category)))
                records.AddRange(await item.Query(db, id).ToListAsync());
            return (role, records);
        }

        public static string[] AllowedCategories(string role) =>
            Categories.Where(item => CanAccess(role, item.Name)).Select(item => item.Name).ToArray();

        public static async Task ChangeVisibilityAsync(int employeeId, HiddenRecord selected, bool delete)
        {
            using var db = new SalesManagementContext();
            using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
            string role = await GetRoleAsync(db, employeeId);
            if (!CanAccess(role, selected.Category) || (delete && role != "管理者"))
                throw new InvalidOperationException("この操作を実行する権限がありません。");

            var category = Categories.Single(item => item.Name == selected.Category);
            var current = await category.Query(db, selected.Id).SingleOrDefaultAsync();
            if (current != selected)
                throw new InvalidOperationException("対象が変更されました。検索し直してください。");

            var entity = await db.FindAsync(category.EntityType, selected.Id);
            if (entity == null)
                throw new InvalidOperationException("対象が見つかりません。検索し直してください。");

            var flag = db.Entry(entity).Property(category.FlagProperty);
            if (flag.CurrentValue is not int currentFlag || currentFlag != category.HiddenFlag)
                throw new InvalidOperationException("対象は非表示ではありません。検索し直してください。");

            flag.CurrentValue = delete ? DeletedFlag : 0;
            await db.SaveChangesAsync();
            await transaction.CommitAsync();
        }
    }
}
