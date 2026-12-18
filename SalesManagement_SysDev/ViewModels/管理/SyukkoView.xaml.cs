using System;
using System.Data;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Microsoft.EntityFrameworkCore;

namespace SalesManagement_SysDev
{
    public partial class SyukkoView : UserControl
    {
        private readonly int _loginEmployeeId;
        private bool _changingSelection;
        public event EventHandler? SearchRequested;
        public bool IsBusy { get; private set; }
        public string DisplayLoadError { get; private set; } = "";

        public SyukkoView() : this(0) { }
        public SyukkoView(int loginEmployeeId)
        {
            InitializeComponent();
            _loginEmployeeId = loginEmployeeId;
        }

        public bool CanLeave()
        {
            if (!IsBusy) return true;
            MessageBox.Show("処理が終わるまでお待ちください。");
            return false;
        }

        private async Task<bool> RunAsync(Func<Task> action)
        {
            if (IsBusy) return false;
            IsBusy = true;
            mainPanel.IsEnabled = false;
            DisplayLoadError = "";
            txtMessage.Text = "出庫情報を読み込んでいます…";
            try { await action(); return true; }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine(ex);
                DisplayLoadError = ReadError(ex);
                txtMessage.Text = DisplayLoadError;
                return false;
            }
            finally { IsBusy = false; mainPanel.IsEnabled = true; UpdateActions(); }
        }

        public async Task<bool> OpenSyukkoAsync(int id)
        {
            return await RunAsync(async () =>
            {
                using var db = new SalesManagementContext();
                var rows = await ReadRowsAsync(db, _loginEmployeeId, new SyukkoFilter { ExactId = id });
                if (rows.Count == 0)
                    throw new InvalidOperationException("対象の出庫は存在しないか、非表示になっています。検索結果を更新してください。");
                BindRows(rows, id);
                txtMessage.Text = $"出庫ID：{id} をDBから再取得しました。";
            });
        }

        private void BindRows(List<SyukkoRow> rows, int? selectedId)
        {
            _changingSelection = true;
            try
            {
                gridSyukkos.ItemsSource = rows;
                gridSyukkos.SelectedItem = rows.FirstOrDefault(x => x.Id == selectedId) ?? rows.FirstOrDefault();
            }
            finally { _changingSelection = false; }
            UpdateDetails();
        }

        private void UpdateDetails()
        {
            txtHideReason.Clear();
            UpdateActions();
            if (gridSyukkos.SelectedItem is SyukkoRow row)
            {
                gridDetails.ItemsSource = row.Details;
                txtSelected.Text = $"出庫ID：{row.Id}　受注ID：{row.OrderId}　顧客：{row.Client}　営業所：{row.Office}　担当者：{row.Employee}　状態：{row.State}";
                txtDetailTotal.Text = row.Total.HasValue ? $"合計：{row.Total.Value:N0} 円" : "合計：—（受注明細との照合が必要）";
            }
            else
            {
                gridDetails.ItemsSource = null;
                txtSelected.Text = "出庫を選択すると、ここに選択内容を表示します。";
                txtDetailTotal.Text = "合計：—";
            }
        }

        private void Syukkos_SelectionChanged(object sender, SelectionChangedEventArgs e)
        { if (!_changingSelection) UpdateDetails(); }
        private void Clear_Click(object sender, RoutedEventArgs e)
        {
            if (IsBusy) return;
            BindRows(new List<SyukkoRow>(), null);
            txtMessage.Text = "出庫検索で表示する伝票を選択してください。";
        }
        private void ShowSearch_Click(object sender, RoutedEventArgs e)
        { if (!IsBusy) SearchRequested?.Invoke(this, EventArgs.Empty); }

        private void UpdateActions()
        {
            if (btnConfirm != null)
                btnConfirm.IsEnabled = !IsBusy && gridSyukkos.SelectedItem is SyukkoRow row && row.RawState == 0;
            if (btnHide != null && txtHideReason != null)
                btnHide.IsEnabled = txtHideReason.IsEnabled = btnConfirm?.IsEnabled == true;
        }

        private async void Hide_Click(object sender, RoutedEventArgs e)
        {
            if (IsBusy || gridSyukkos.SelectedItem is not SyukkoRow row || row.RawState != 0) return;
            string reason = txtHideReason.Text.Trim();
            if (reason.Length == 0)
            { txtMessage.Text = "非表示理由を入力してください。"; txtHideReason.Focus(); return; }
            if (MessageBox.Show($"出庫ID：{row.Id} を非表示にしますか？\n在庫数は変更しません。\n理由：{reason}",
                "非表示の確認", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;

            await RunAsync(async () =>
            {
                using var db = new SalesManagementContext();
                using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
                await CheckPermissionAsync(db, _loginEmployeeId);
                var syukko = await db.TSyukkos.SingleOrDefaultAsync(x =>
                    x.SyId == row.Id && x.SyFlag == 0 && x.SyStateFlag == 0);
                if (syukko == null)
                    throw new InvalidOperationException("対象が変更されました。出庫検索から開き直してください。");
                if (await db.TArrivals.AnyAsync(x => x.OrId == syukko.OrId) ||
                    await db.TShipments.AnyAsync(x => x.OrId == syukko.OrId))
                    throw new InvalidOperationException("既に入荷または出荷伝票が存在するため、非表示にできません。");

                syukko.SyFlag = 2;
                syukko.SyHidden = reason;
                await db.SaveChangesAsync();
                await tx.CommitAsync();
                BindRows(new List<SyukkoRow>(), null);
                txtMessage.Text = $"出庫ID：{row.Id} を非表示にしました。";
            });
        }

        private async void Confirm_Click(object sender, RoutedEventArgs e)
        {
            if (IsBusy || gridSyukkos.SelectedItem is not SyukkoRow row || row.RawState != 0) return;
            int id = row.Id;
            if (MessageBox.Show($"出庫ID：{id} を確定しますか？\n営業所への発送を確認してください。入荷伝票を作成します。在庫数量は変更しません。",
                "出庫確定", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            await RunAsync(async () =>
            {
                int arrivalId;
                using (var db = new SalesManagementContext())
                {
                    await CheckPermissionAsync(db, _loginEmployeeId);
                    using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
                    var syukko = await db.TSyukkos.Include(x => x.TSyukkoDetails)
                        .SingleOrDefaultAsync(x => x.SyId == id);
                    if (syukko == null || syukko.SyFlag != 0 || syukko.SyStateFlag != 0)
                        throw new InvalidOperationException("対象は更新済み、非表示、または未確定ではありません。出庫検索から開き直してください。");
                    if (syukko.TSyukkoDetails.Count == 0 || syukko.TSyukkoDetails.Any(d => d.PrId <= 0 || d.SyQuantity <= 0))
                        throw new InvalidOperationException("商品または数量が不正な出庫明細があります。元データを確認してください。");
                  
                    if (await db.TArrivals.AnyAsync(x => x.OrId == syukko.OrId) ||
                        await db.TShipments.AnyAsync(x => x.OrId == syukko.OrId))
                        throw new InvalidOperationException("この受注の入荷または出荷伝票が既に存在します。重複作成せずに中止しました。");
                    var arrival = new TArrival
                    {
                        OrId = syukko.OrId, ClId = syukko.ClId, SoId = syukko.SoId,
                        EmId = null, ArDate = null, ArStateFlag = 0, ArFlag = 0, ArHidden = null
                    };
                    foreach (var detail in syukko.TSyukkoDetails)
                        arrival.TArrivalDetails.Add(new TArrivalDetail
                        {
                            PrId = detail.PrId, ArQuantity = detail.SyQuantity
                        });
                    db.TArrivals.Add(arrival);
                    syukko.SyDate = DateTime.Today;
                    syukko.EmId = _loginEmployeeId;
                    syukko.SyStateFlag = 1;
                    await db.SaveChangesAsync();
                    await tx.CommitAsync();
                    arrivalId = arrival.ArId;
                }
                string success = $"出庫ID：{id} を確定しました。入荷ID：{arrivalId} を作成しました。営業担当または管理者が入荷管理で確認してください。";
                gridSyukkos.ItemsSource = null;
                UpdateDetails();
                try
                {
                    using var db = new SalesManagementContext();
                    BindRows(await ReadRowsAsync(db, _loginEmployeeId, new SyukkoFilter { ExactId = id }), id);
                    txtMessage.Text = success;
                }
                catch (Exception ex)
                {
                    txtMessage.Text = success + "\n保存は完了しています。一覧の再表示に失敗しました。出庫検索から開き直してください。\n" + ReadError(ex);
                }
            });
        }

        internal static async Task CheckPermissionAsync(SalesManagementContext db, int loginId)
        {
            if (loginId <= 0)
                throw new InvalidOperationException("メニューからログイン社員IDを渡して出庫管理を開いてください。");
            bool allowed = await db.MEmployees.AsNoTracking().AnyAsync(x => x.EmId == loginId && x.EmFlag == 0 &&
                (x.Po.PoName.Trim() == "管理者" || x.Po.PoName.Trim() == "物流" || x.Po.PoName.Trim() == "物流担当"));
            if (!allowed)
                throw new InvalidOperationException("出庫管理を利用する権限がありません。再ログインしてください。");
        }

        internal static async Task<List<SyukkoRow>> ReadRowsAsync(SalesManagementContext db, int loginId, SyukkoFilter filter)
        {
            filter.Validate();
            await CheckPermissionAsync(db, loginId);
            var query = db.TSyukkos.AsNoTracking().Where(x => x.SyFlag == 0);
            if (filter.ExactId.HasValue) query = query.Where(x => x.SyId == filter.ExactId.Value);
            if (filter.IdPrefix.Length > 0) query = query.Where(x => x.SyId.ToString().StartsWith(filter.IdPrefix));
            if (filter.OrderIdPrefix.Length > 0) query = query.Where(x => x.OrId.ToString().StartsWith(filter.OrderIdPrefix));
            if (filter.ClientId.HasValue) query = query.Where(x => x.ClId == filter.ClientId.Value);
            if (filter.OfficeId.HasValue) query = query.Where(x => x.SoId == filter.OfficeId.Value);
            if (filter.State == -1) query = query.Where(x => x.SyStateFlag == null);
            else if (filter.State.HasValue) query = query.Where(x => x.SyStateFlag == filter.State.Value);
            if (filter.From.HasValue) query = query.Where(x => x.SyDate >= filter.From.Value.Date);
            if (filter.To.HasValue) query = query.Where(x => x.SyDate <= filter.To.Value.Date);

            var headers = await query.Include(x => x.TSyukkoDetails).AsSingleQuery()
                .OrderByDescending(x => x.SyId).ToListAsync();
            if (headers.Count == 0) return new List<SyukkoRow>();
            var clients = await db.MClients.AsNoTracking().Where(c => query.Any(h => h.ClId == c.ClId))
                .Select(c => new { c.ClId, c.ClName })
                .ToDictionaryAsync(c => c.ClId, c => c.ClName);
            var offices = await db.MSalesOffices.AsNoTracking().Where(s => query.Any(h => h.SoId == s.SoId))
                .Select(s => new { s.SoId, s.SoName })
                .ToDictionaryAsync(s => s.SoId, s => s.SoName);
            var employees = await db.MEmployees.AsNoTracking().Where(em => query.Any(h => h.EmId == em.EmId))
                .Select(em => new { em.EmId, em.EmName })
                .ToDictionaryAsync(em => em.EmId, em => em.EmName);
            var products = await db.MProducts.AsNoTracking()
                .Where(p => query.Any(h => h.TSyukkoDetails.Any(d => d.PrId == p.PrId)))
                .Select(p => new { p.PrId, p.PrName })
                .ToDictionaryAsync(p => p.PrId, p => p.PrName);
            
            var orderLines = await db.TOrderDetails.AsNoTracking().Where(d => query.Any(h => h.OrId == d.OrId))
                .Select(d => new { d.OrId, d.PrId, d.OrQuantity, d.OrTotalPrice }).ToListAsync();
            var prices = orderLines.GroupBy(d => new { d.OrId, d.PrId })
                .ToDictionary(g => (g.Key.OrId, g.Key.PrId), g => new
                {
                    Quantity = g.Sum(d => (long)d.OrQuantity),
                    Amount = g.Sum(d => d.OrTotalPrice),
                    Valid = g.All(d => d.OrQuantity > 0)
                });
            var result = new List<SyukkoRow>();
            foreach (var header in headers)
            {
                var row = new SyukkoRow
                {
                    Id = header.SyId, OrderId = header.OrId, Date = header.SyDate, RawState = header.SyStateFlag,
                    Client = clients.TryGetValue(header.ClId, out var client) ? client : $"（顧客未登録：{header.ClId}）",
                    Office = offices.TryGetValue(header.SoId, out var office) ? office : $"（営業所未登録：{header.SoId}）",
                    Employee = !header.EmId.HasValue ? "未担当" :
                        employees.TryGetValue(header.EmId.Value, out var employee) ? employee : $"（社員未登録：{header.EmId}）"
                };
                foreach (var group in header.TSyukkoDetails.GroupBy(d => d.PrId).OrderBy(g => g.Key))
                {
                    long quantity = group.Sum(d => (long)d.SyQuantity);
                    decimal? amount = prices.TryGetValue((header.OrId, group.Key), out var price) &&
                        price.Valid && quantity > 0 && price.Quantity == quantity ? price.Amount : (decimal?)null;
                    row.Details.Add(new SyukkoLine
                    {
                        ProductId = group.Key, Quantity = quantity, Total = amount,
                        ProductName = products.TryGetValue(group.Key, out var product) ? product : $"（商品未登録：{group.Key}）"
                    });
                }
                result.Add(row);
            }
            return result;
        }

        internal static string ConnectionLabel()
        {
            try
            {
                using var db = new SalesManagementContext();
                var c = db.Database.GetDbConnection();
                return $"\n接続先：{c.DataSource} ／ DB：{c.Database}";
            }
            catch { return ""; }
        }
        internal static string ReadError(Exception error)
        {
            var cause = error.GetBaseException();
            string message = System.Text.RegularExpressions.Regex.Replace(cause.Message,
                @"(?i)(password|pwd)\s*=\s*(?:""[^""]*""|'[^']*'|[^;\r\n]*)", "$1=***");
            if (message.Length > 1200) message = message.Substring(0, 1200);
            return "出庫処理に失敗しました。" + ConnectionLabel() + "\n" + message;
        }

        public sealed class SyukkoRow
        {
            public int Id { get; set; }
            public int OrderId { get; set; }
            public DateTime? Date { get; set; }
            public string Client { get; set; } = "";
            public string Office { get; set; } = "";
            public string Employee { get; set; } = "";
            public int? RawState { get; set; }
            public string State => RawState switch { 0 => "未出庫", 1 => "出庫済", null => "未設定", _ => "不明" };
            public List<SyukkoLine> Details { get; set; } = new();
            public decimal? Total => Details.Count > 0 && Details.All(d => d.Total.HasValue)
                ? Details.Sum(d => d.Total.GetValueOrDefault()) : (decimal?)null;
        }
        public sealed class SyukkoLine
        {
            public int ProductId { get; set; }
            public string ProductName { get; set; } = "";
            public long Quantity { get; set; }
            public decimal? Total { get; set; }
        }
        public sealed class SyukkoFilter
        {
            public int? ExactId { get; set; }
            public string IdPrefix { get; set; } = "";
            public string OrderIdPrefix { get; set; } = "";
            public int? ClientId { get; set; }
            public int? OfficeId { get; set; }
            public int? State { get; set; }
            public DateTime? From { get; set; }
            public DateTime? To { get; set; }
            public void Validate()
            {
                if (IdPrefix.Any(c => c < '0' || c > '9') || OrderIdPrefix.Any(c => c < '0' || c > '9'))
                    throw new InvalidOperationException("IDは半角数字で入力してください。");
                if (State.HasValue && State != -1 && State != 0 && State != 1)
                    throw new InvalidOperationException("状態を選択し直してください。");
                if (From.HasValue && To.HasValue && From.Value.Date > To.Value.Date)
                    throw new InvalidOperationException("開始日は終了日以前にしてください。");
            }
        }
    }
}
