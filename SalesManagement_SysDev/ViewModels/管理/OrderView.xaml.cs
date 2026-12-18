using System;
using System.ComponentModel;
using System.Collections.ObjectModel;
using System.Collections.Generic;
using System.Text.Json;
using System.Data;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Microsoft.EntityFrameworkCore;

namespace SalesManagement_SysDev
{
    public partial class OrderView : UserControl
    {
        private readonly int _loginEmployeeId;
        private readonly ObservableCollection<LineRow> _draft = new();
        private readonly HashSet<int> _registeredOrderIds = new();
        private bool _initialized;
        private bool _dirty;
        private enum PendingAction { None, Register, Update, Hide }

        private PendingAction _pending;
        private int? _defaultOfficeId;
        private bool _canEdit;
        private bool _restoringSelection;
        private List<MClient> _clients = new();
        private List<MSalesOffice> _offices = new();
        private int? _editingId;
        private string _editStamp = "";
        private string _loginEmployeeLabel = "";

        public bool IsBusy { get; private set; }
        public event EventHandler? SearchRequested;
        public string DisplayLoadError { get; private set; } = "";

        public sealed class LineRow : INotifyPropertyChanged
        {
            public int ProductId { get; set; }
            public string ProductName { get; set; } = "";
            public decimal UnitPrice { get; set; }
            private int _quantity;
            private decimal _total;
            public int Quantity
            {
                get => _quantity;
                set { _quantity = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Quantity))); }
            }
            public decimal Total
            {
                get => _total;
                set { _total = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Total))); }
            }
            public event PropertyChangedEventHandler? PropertyChanged;
        }

        public sealed class OrderRow
        {
            public int Id { get; set; }
            public DateTime Date { get; set; }
            public string Client { get; set; } = "";
            public string Office { get; set; } = "";
            public int? StateFlag { get; set; }
            public decimal Total { get; set; }
            public string State => GetStateLabel(StateFlag);
        }

        private static string GetStateLabel(int? stateFlag) => stateFlag switch
        {
            0 => "未確定",
            1 => "確定済",
            null => "未設定",
            _ => "不明"
        };

        public OrderView(int loginEmployeeId)
        {
            InitializeComponent();
            _loginEmployeeId = loginEmployeeId;
            gridDraft.ItemsSource = _draft;
            cmbClient.SelectionChanged += (_, _) => MarkDirty();
            cmbOffice.SelectionChanged += (_, _) => MarkDirty();
            dpOrderDate.SelectedDateChanged += (_, _) => MarkDirty();
            txtCharge.TextChanged += (_, _) => MarkDirty();
            ShowTotal();
            RefreshButtons();
        }

        private void MarkDirty()
        {
            if (!_initialized || IsBusy) return;
            _dirty = true;
            SetPending(PendingAction.None);
        }

        private void SetPending(PendingAction action)
        {
            _pending = action;
            txtPending.Text = action switch
            {
                PendingAction.Register => "登録を実行するには確定を押してください。",
                PendingAction.Update => "更新を実行するには確定を押してください。",
                PendingAction.Hide => "非表示を実行するには確定を押してください。",
                _ => "操作を選択してから確定を押してください。"
            };
            RefreshButtons();
        }

        private void RefreshButtons()
        {
            bool ready = _initialized && !IsBusy;
            bool editable = ready && (!_editingId.HasValue || _canEdit);
            btnRegister.IsEnabled = editable && !_editingId.HasValue;
            btnUpdate.IsEnabled = editable && _editingId.HasValue;
            btnHide.IsEnabled = ready && _editingId.HasValue;
            txtHideReason.IsEnabled = btnHide.IsEnabled;
            btnClear.IsEnabled = ready;
            btnApply.IsEnabled = ready && _pending != PendingAction.None;
            btnConfirmOrder.IsEnabled = ready && _canEdit && !_dirty && _pending == PendingAction.None;
            cmbClient.IsEnabled = editable;
            cmbOffice.IsEnabled = editable;
            dpOrderDate.IsEnabled = editable;
            txtCharge.IsReadOnly = !editable;
            lineInput.IsEnabled = editable;
            gridDraft.IsReadOnly = _editingId.HasValue && !_canEdit;
        }

        public bool CanLeave()
        {
            if (IsBusy)
            {
                MessageBox.Show("処理が終わるまでお待ちください。");
                return false;
            }
            if (!CommitDraftEdits()) return false;
            return !_dirty || MessageBox.Show("未保存の入力を破棄しますか？", "確認",
                MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;
        }

        internal static async Task CheckPermissionAsync(SalesManagementContext db, int employeeId)
        {
            bool allowed = await db.MEmployees.AsNoTracking().AnyAsync(x =>
                x.EmId == employeeId && x.EmFlag == 0 &&
                (x.Po.PoName == "管理者" || x.Po.PoName == "営業" || x.Po.PoName == "営業担当"));
            if (!allowed)
                throw new InvalidOperationException("受注管理を利用する権限がありません。再ログインしてください。");
        }

        private async Task RunAsync(Func<Task> action)
        {
            if (IsBusy) return;
            IsBusy = true;
            mainPanel.IsEnabled = false;
            RefreshButtons();
            txtMessage.Text = "処理中です…";
            try { await action(); }
            catch (InvalidOperationException ex) { txtMessage.Text = ex.Message; }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine(ex);
                txtMessage.Text = "処理に失敗しました。DB接続・制約・入力内容を確認してください。";
            }
            finally
            {
                IsBusy = false;
                mainPanel.IsEnabled = true;
                RefreshButtons();
            }
        }

        private async Task InitializeAsync(SalesManagementContext db)
        {
            if (_initialized) return;
            await CheckPermissionAsync(db, _loginEmployeeId);
            _clients = await db.MClients.AsNoTracking().Where(x => x.ClFlag == 0)
                .OrderBy(x => x.ClId).ToListAsync();
            _offices = await db.MSalesOffices.AsNoTracking()
                .Where(x => x.SoFlag == 0).OrderBy(x => x.SoId).ToListAsync();
            cmbProduct.ItemsSource = await db.MProducts.AsNoTracking()
                .Where(x => x.PrFlag == 0).OrderBy(x => x.PrId).ToListAsync();
            var employee = await db.MEmployees.AsNoTracking()
                .SingleAsync(x => x.EmId == _loginEmployeeId);
            _loginEmployeeLabel = $"{employee.EmId}：{employee.EmName}";
            _defaultOfficeId = employee.SoId;
            _initialized = true;
            ResetDraft();
        }

        private async void View_Loaded(object sender, RoutedEventArgs e)
        {
            if (_initialized) return;
            await RunAsync(async () =>
            {
                using var db = new SalesManagementContext();
                await InitializeAsync(db);
                txtMessage.Text = "0件を表示しています。";
            });
        }

        private void ShowTotal()
        {
            txtTotal.Text = $"合計：{_draft.Sum(x => x.Total):N0} 円";
        }

        private void AddLine_Click(object sender, RoutedEventArgs e)
        {
            if (!CommitDraftEdits()) return;
            if (!_initialized || IsBusy) return;
            if (cmbProduct.SelectedItem is not MProduct product ||
                !int.TryParse(txtQuantity.Text.Trim(), out int quantity) || quantity <= 0)
            {
                txtMessage.Text = "商品を選択し、数量を1以上の整数で入力してください。";
                return;
            }

            if (_draft.Any(x => x.ProductId == product.PrId))
            {
                txtMessage.Text = "同じ商品は追加済みです。明細を削除してから数量を指定して追加してください。";
                return;
            }

            decimal price = product.Price;
            decimal total = decimal.Round(price * quantity, 0, MidpointRounding.AwayFromZero);
            if (price < 0 || total > 9999999999m)
            {
                txtMessage.Text = "商品価格または明細金額がDBの保存範囲外です。";
                return;
            }
            var addedLine = new LineRow
            {
                ProductId = product.PrId,
                ProductName = product.PrName,
                UnitPrice = price,
                Quantity = quantity,
                Total = total
            };
            _draft.Add(addedLine);
            gridDraft.SelectedItem = addedLine;
            gridDraft.ScrollIntoView(addedLine);
            MarkDirty();
            ShowTotal();
            txtMessage.Text = "明細を追加しました。まだDBには登録されていません。";
        }

        private void RemoveLine_Click(object sender, RoutedEventArgs e)
        {
            if (!CommitDraftEdits()) return;
            if (IsBusy) return;
            if (gridDraft.SelectedItem is not LineRow row)
            {
                txtMessage.Text = "削除する明細を選択してください。";
                return;
            }
            if (MessageBox.Show("入力中の明細を削除しますか？", "確認",
                MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
            int removedIndex = _draft.IndexOf(row);
            _draft.RemoveAt(removedIndex);
            if (_draft.Count > 0)
            {
                var remainingLine = _draft[Math.Min(removedIndex, _draft.Count - 1)];
                gridDraft.SelectedItem = remainingLine;
                gridDraft.ScrollIntoView(remainingLine);
            }
            MarkDirty();
            ShowTotal();
        }

        private void ResetDraft()
        {
            txtEmployee.Text = _loginEmployeeLabel;
            _editingId = null;
            _editStamp = "";
            _canEdit = false;
            txtMode.Text = "新規受注を登録できます。";
            txtSavedId.Clear();
            cmbClient.ItemsSource = _clients;
            cmbOffice.ItemsSource = _offices;
            cmbOffice.SelectedValue = _defaultOfficeId;
            _draft.Clear();
            cmbClient.SelectedIndex = -1;
            cmbProduct.SelectedIndex = -1;
            txtCharge.Clear();
            txtHideReason.Clear();
            txtQuantity.Text = "1";
            dpOrderDate.SelectedDate = DateTime.Today;
            _dirty = false;
            SetPending(PendingAction.None);
            ShowTotal();
        }

        private void Clear_Click(object sender, RoutedEventArgs e)
        {
            if (IsBusy) return;
            if ((_dirty || !CommitDraftEdits()) && MessageBox.Show("未保存の入力をクリアしますか？", "確認",
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            gridDraft.CancelEdit(DataGridEditingUnit.Cell);
            gridDraft.CancelEdit(DataGridEditingUnit.Row);
            RestoreSelection(null);
            ResetDraft();
            txtMessage.Text = "入力をクリアしました。";
        }

        private void Register_Click(object sender, RoutedEventArgs e)
        {
            if (CommitDraftEdits()) SetPending(PendingAction.Register);
        }

        private void Update_Click(object sender, RoutedEventArgs e)
        {
            if (CommitDraftEdits()) SetPending(PendingAction.Update);
        }

        private void Hide_Click(object sender, RoutedEventArgs e)
        {
            if (CanLeave()) SetPending(PendingAction.Hide);
        }

        private async void Apply_Click(object sender, RoutedEventArgs e)
        {
            if (!CommitDraftEdits()) return;
            switch (_pending)
            {
                case PendingAction.Register:
                case PendingAction.Update:
                    await SaveAsync();
                    break;
                case PendingAction.Hide:
                    await HideAsync();
                    break;
            }
        }

        private Task SaveAsync()
        {
            return RunAsync(async () =>
            {
                using var db = new SalesManagementContext();
                if (cmbClient.SelectedValue is not int clientId ||
                    cmbOffice.SelectedValue is not int officeId ||
                    !dpOrderDate.SelectedDate.HasValue || _draft.Count == 0)
                    throw new InvalidOperationException("顧客・営業所・受注日と1件以上の明細が必要です。");

                string operation = _editingId.HasValue ? "更新" : "登録";
                if (MessageBox.Show($"明細{_draft.Count}件、合計{_draft.Sum(x => x.Total):N0}円の受注を{operation}しますか？",
                    "受注" + operation, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                {
                    txtMessage.Text = $"{operation}をキャンセルしました。";
                    return;
                }

                using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
                await CheckPermissionAsync(db, _loginEmployeeId);
                if (!await db.MClients.AnyAsync(x => x.ClId == clientId && x.ClFlag == 0) ||
                    !await db.MSalesOffices.AnyAsync(x => x.SoId == officeId && x.SoFlag == 0))
                    throw new InvalidOperationException("顧客または営業所が利用できません。一度画面を開き直してください。");
                if (_draft.Any(x => x.Quantity <= 0 || x.Total < 0 || x.Total > 9999999999m))
                    throw new InvalidOperationException("数量・明細金額を確認してください。");
                if (txtCharge.Text.Trim().Length > 50)
                    throw new InvalidOperationException("顧客担当者名は50文字以内で入力してください。");

                foreach (var line in _draft)
                {
                    var product = await db.MProducts.AsNoTracking()
                        .SingleOrDefaultAsync(x => x.PrId == line.ProductId && x.PrFlag == 0);
                    if (product == null || (!_editingId.HasValue && product.Price != line.UnitPrice))
                        throw new InvalidOperationException("商品の状態または価格が変わっています。画面を開き直して入力してください。");
                }

                TOrder order;
                if (_editingId.HasValue)
                {
                    order = await db.TOrders.SingleOrDefaultAsync(x => x.OrId == _editingId.Value && x.OrFlag == 0)
                        ?? throw new InvalidOperationException("対象の受注が見つかりません。");
                    if (order.OrStateFlag != 0 || await db.TChumons.AnyAsync(x => x.OrId == order.OrId))
                        throw new InvalidOperationException("確定済み・送信済みの受注は編集できません。");
                    var oldLines = await db.TOrderDetails.Where(x => x.OrId == order.OrId).ToListAsync();
                    if (Stamp(order, oldLines) != _editStamp)
                        throw new InvalidOperationException("別の操作で受注が変更されました。編集し直してください。");
                    db.TOrderDetails.RemoveRange(oldLines);
                    order.ClId = clientId;
                    order.SoId = officeId;
                    order.OrDate = dpOrderDate.SelectedDate.Value.Date;
                    order.ClCharge = txtCharge.Text.Trim();
                }
                else
                {
                    order = new TOrder
                    {
                        ClId = clientId,
                        SoId = officeId,
                        EmId = _loginEmployeeId,
                        OrDate = dpOrderDate.SelectedDate.Value.Date,
                        ClCharge = txtCharge.Text.Trim(),
                        OrFlag = 0,
                        OrStateFlag = 0
                    };
                    db.TOrders.Add(order);
                    await db.SaveChangesAsync();
                }
                foreach (var line in _draft)
                    db.TOrderDetails.Add(new TOrderDetail
                    {
                        OrId = order.OrId,
                        PrId = line.ProductId,
                        OrQuantity = line.Quantity,
                        OrTotalPrice = line.Total
                    });
                await db.SaveChangesAsync();
                await transaction.CommitAsync();
                if (!_editingId.HasValue) _registeredOrderIds.Add(order.OrId);
                ResetDraft();
                await ReloadAfterSaveAsync(db, $"受注ID：{order.OrId} を{operation}しました。");
            });
        }

        internal static IQueryable<OrderRow> ProjectOrders(IQueryable<TOrder> orders) =>
            orders.OrderByDescending(x => x.OrId).Select(x => new OrderRow
            {
                Id = x.OrId,
                Date = x.OrDate,
                Client = x.Cl.ClName,
                Office = x.So.SoName,
                StateFlag = x.OrStateFlag,
                Total = x.TOrderDetails.Sum(d => (decimal?)d.OrTotalPrice) ?? 0m
            });

        private async Task ReloadAfterSaveAsync(SalesManagementContext db, string message)
        {
            try
            {
                int[] ids = _registeredOrderIds.ToArray();
                gridOrders.ItemsSource = ids.Length == 0 ? null : await ProjectOrders(
                    db.TOrders.AsNoTracking().Where(x => x.OrFlag == 0 && ids.Contains(x.OrId))).ToListAsync();
                txtMessage.Text = message;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine(ex);
                gridOrders.ItemsSource = null;
                txtMessage.Text = message + " 新規受注一覧の更新に失敗しました。受注検索で確認してください。";
            }
        }

        private void RestoreSelection(int? orderId)
        {
            _restoringSelection = true;
            try
            {
                gridOrders.SelectedItem = gridOrders.Items.OfType<OrderRow>()
                    .FirstOrDefault(x => x.Id == orderId);
            }
            finally { _restoringSelection = false; }
        }

        private async void Orders_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (IsBusy || _restoringSelection) return;
            if (gridOrders.SelectedItem is not OrderRow row) return;
            if (!CanLeave())
            {
                RestoreSelection(_editingId);
                return;
            }

            await RunAsync(async () =>
            {
                using var db = new SalesManagementContext();
                await LoadOrderForFormAsync(db, row.Id);
            });
            RestoreSelection(_editingId);
        }

        public async Task<bool> OpenOrderAsync(int orderId)
        {
            if (IsBusy)
            {
                DisplayLoadError = "処理が終わるまでお待ちください。";
                return false;
            }

            bool opened = false;
            DisplayLoadError = "";
            await RunAsync(async () =>
            {
                using var db = new SalesManagementContext();
                await InitializeAsync(db);
                await LoadOrderForFormAsync(db, orderId);
                RestoreSelection(orderId);
                opened = true;
            });
            if (!opened) DisplayLoadError = txtMessage.Text;
            return opened;
        }

        private bool CommitDraftEdits()
        {
            return gridDraft.CommitEdit(DataGridEditingUnit.Cell, true)
                && gridDraft.CommitEdit(DataGridEditingUnit.Row, true);
        }

        private void Draft_CellEditEnding(object sender, DataGridCellEditEndingEventArgs e)
        {
            if (e.EditAction != DataGridEditAction.Commit || e.Row.Item is not LineRow line
                || e.EditingElement is not TextBox input) return;
            if (!int.TryParse(input.Text.Trim(), out int quantity) || quantity <= 0)
            {
                e.Cancel = true;
                txtMessage.Text = "数量は1以上の整数で入力してください。";
                return;
            }
            decimal total = decimal.Round(line.UnitPrice * quantity, 0, MidpointRounding.AwayFromZero);
            if (total > 9999999999m)
            {
                e.Cancel = true;
                txtMessage.Text = "明細金額が上限を超えています。数量を減らしてください。";
                return;
            }
            if (line.Quantity != quantity)
            {
                line.Quantity = quantity;
                line.Total = total;
                MarkDirty();
                ShowTotal();
            }
        }

        private void ShowSearch_Click(object sender, RoutedEventArgs e)
        {
            if (!CanLeave()) return;
            RestoreSelection(null);
            ResetDraft();
            SearchRequested?.Invoke(this, EventArgs.Empty);
        }

        private static string Stamp(TOrder order, IEnumerable<TOrderDetail> lines)
        {
            return JsonSerializer.Serialize(new
            {
                order.ClId,
                order.SoId,
                order.OrDate,
                order.ClCharge,
                order.OrStateFlag,
                Lines = lines.OrderBy(x => x.OrDetailId)
                    .Select(x => new { x.OrDetailId, x.PrId, x.OrQuantity, x.OrTotalPrice }).ToArray()
            });
        }

        private async Task LoadOrderForFormAsync(SalesManagementContext db, int orderId)
        {
            await CheckPermissionAsync(db, _loginEmployeeId);
            var order = await db.TOrders.AsNoTracking().Include(x => x.Em)
                .Include(x => x.Cl).Include(x => x.So)
                .Include(x => x.TOrderDetails).ThenInclude(x => x.Pr)
                .SingleOrDefaultAsync(x => x.OrId == orderId && x.OrFlag == 0)
                ?? throw new InvalidOperationException("対象の受注が見つかりません。");
            bool canEdit = order.OrStateFlag == 0 && !await db.TChumons.AnyAsync(x => x.OrId == orderId);
            var lines = order.TOrderDetails.OrderBy(x => x.OrDetailId).ToList();

            ResetDraft();
            _editingId = order.OrId;
            txtHideReason.Clear();
            _canEdit = canEdit;
            _editStamp = Stamp(order, lines);
            txtMode.Text = canEdit ? "受注編集（未確定）" : "受注照会";
            txtSavedId.Text = order.OrId.ToString();
            if (!_clients.Any(x => x.ClId == order.ClId))
                cmbClient.ItemsSource = _clients.Append(order.Cl).ToList();
            if (!_offices.Any(x => x.SoId == order.SoId))
                cmbOffice.ItemsSource = _offices.Append(order.So).ToList();
            cmbClient.SelectedValue = order.ClId;
            cmbOffice.SelectedValue = order.SoId;
            dpOrderDate.SelectedDate = order.OrDate;
            txtCharge.Text = order.ClCharge ?? "";
            txtEmployee.Text = $"{order.EmId}：{order.Em.EmName}";

            foreach (var line in lines)
                _draft.Add(new LineRow
                {
                    ProductId = line.PrId,
                    ProductName = line.Pr.PrName,
                    Quantity = line.OrQuantity,
                    Total = line.OrTotalPrice,
                    UnitPrice = line.OrQuantity > 0 ? line.OrTotalPrice / line.OrQuantity : 0
                });
            ShowTotal();
            txtMessage.Text = $"受注ID：{orderId}　{GetStateLabel(order.OrStateFlag)}";
        }

        private Task HideAsync()
        {
            if (_editingId is not int id) return Task.CompletedTask;
            string reason = txtHideReason.Text.Trim();
            if (reason.Length == 0)
            {
                txtMessage.Text = "非表示理由を入力してください。";
                txtHideReason.Focus();
                return Task.CompletedTask;
            }
            if (MessageBox.Show($"受注ID：{id} を非表示にしますか？\n理由：{reason}", "非表示の確認",
                MessageBoxButton.YesNo) != MessageBoxResult.Yes) return Task.CompletedTask;

            return RunAsync(async () =>
            {
                using var db = new SalesManagementContext();
                using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
                await CheckPermissionAsync(db, _loginEmployeeId);
                var order = await db.TOrders.SingleOrDefaultAsync(x => x.OrId == id && x.OrFlag == 0)
                    ?? throw new InvalidOperationException("対象の受注が見つかりません。");
                order.OrFlag = 2;
                order.OrHidden = reason;
                await db.SaveChangesAsync();
                await tx.CommitAsync();
                _registeredOrderIds.Remove(id);
                ResetDraft();
                await ReloadAfterSaveAsync(db, $"受注ID：{id} を非表示にしました。");
            });
        }

        private async void ConfirmOrder_Click(object sender, RoutedEventArgs e)
        {
            if (IsBusy || !_canEdit || !CommitDraftEdits() || _dirty ||
                _pending != PendingAction.None || _editingId is not int id) return;
            if (MessageBox.Show($"受注ID：{id} を確定し、注文管理へ送信しますか？",
                "受注確定", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;

            await RunAsync(async () =>
            {
                using var db = new SalesManagementContext();

                using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
                await CheckPermissionAsync(db, _loginEmployeeId);
                var order = await db.TOrders.SingleOrDefaultAsync(x => x.OrId == id && x.OrFlag == 0)
                    ?? throw new InvalidOperationException("対象の受注が見つかりません。");
                if (order.OrStateFlag != 0 || await db.TChumons.AnyAsync(x => x.OrId == id))
                    throw new InvalidOperationException("この受注は確定済み、または注文に送信済みです。");
                var details = await db.TOrderDetails.AsNoTracking().Where(x => x.OrId == id).ToListAsync();
                if (Stamp(order, details) != _editStamp)
                    throw new InvalidOperationException("別の操作で受注が変更されました。受注を開き直してください。");
                if (details.Count == 0)
                    throw new InvalidOperationException("明細がない受注は確定できません。");

                var chumon = new TChumon
                {
                    OrId = order.OrId,
                    EmId = null,
                    SoId = order.SoId,
                    ClId = order.ClId,
                    ChDate = DateTime.Today,
                    ChFlag = 0,
                    ChStateFlag = 0
                };
                db.TChumons.Add(chumon);

                await db.SaveChangesAsync();
                foreach (var detail in details)
                    db.TChumonDetails.Add(new TChumonDetail
                    {
                        ChId = chumon.ChId,
                        PrId = detail.PrId,
                        ChQuantity = detail.OrQuantity
                    });
                order.OrStateFlag = 1;
                await db.SaveChangesAsync();
                await tx.CommitAsync();
                ResetDraft();
                await ReloadAfterSaveAsync(db, $"受注ID：{id} を確定しました。注文ID：{chumon.ChId}");
            });
        }
    }
}
