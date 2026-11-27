using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.EntityFrameworkCore;

namespace SalesManagement_SysDev
{
    public partial class EmployeeSearchView : UserControl
    {
        private readonly int _loginEmployeeId;
        private bool _initialized;

        public bool IsBusy { get; private set; }
        public event EventHandler? BackRequested;
        public event Func<int, Task<bool>>? EditRequested;

        public EmployeeSearchView(int loginEmployeeId)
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

        private async Task CheckAdminAsync(SalesManagementContext db)
        {
            bool allowed = await db.MEmployees.AsNoTracking().AnyAsync(x =>
                x.EmId == _loginEmployeeId &&
                x.EmFlag == 0 &&
                x.Po.PoName == "管理者");

            if (!allowed)
            {
                throw new InvalidOperationException(
                    "社員検索を利用する権限がありません。再ログインしてください。");
            }
        }

        private async Task RunAsync(Func<Task> action)
        {
            if (IsBusy) return;

            IsBusy = true;
            mainPanel.IsEnabled = false;
            txtMessage.Text = "処理中です…";

            try
            {
                await action();
            }
            catch (InvalidOperationException ex)
            {
                txtMessage.Text = ex.Message;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine(ex);
                txtMessage.Text =
                    "検索に失敗しました。データベース接続と入力内容を確認してください。";
            }
            finally
            {
                IsBusy = false;
                mainPanel.IsEnabled = true;
            }
        }

        private async Task InitializeAsync(SalesManagementContext db)
        {
            if (_initialized) return;

            cmbOffice.ItemsSource = await db.MSalesOffices.AsNoTracking()
                .OrderBy(x => x.SoId).ToListAsync();
            cmbPosition.ItemsSource = await db.MPositions.AsNoTracking()
                .OrderBy(x => x.PoId).ToListAsync();
            _initialized = true;
        }

        private async void View_Loaded(object sender, RoutedEventArgs e)
        {
            if (!_initialized)
                await SearchAsync(true);
        }

        // 入力した条件をすべて満たす社員を表示する
        private async Task LoadRowsAsync(
            SalesManagementContext db, string idPrefix, string name,
            int? officeId, int? positionId)
        {
            var query = db.MEmployees.AsNoTracking().Where(x => x.EmFlag == 0);

            if (idPrefix != "")
                query = query.Where(x => x.EmId.ToString().StartsWith(idPrefix));
            if (name != "")
                query = query.Where(x => x.EmName.Contains(name));
            if (officeId.HasValue)
                query = query.Where(x => x.SoId == officeId.Value);
            if (positionId.HasValue)
                query = query.Where(x => x.PoId == positionId.Value);

            // パスワードは結果に読み込まない
            gridEmployees.ItemsSource = await query.OrderBy(x => x.EmId)
                .Select(x => new EmployeeView.EmployeeRow
                {
                    Id = x.EmId,
                    Name = x.EmName,
                    OfficeId = x.SoId,
                    Office = x.So.SoName,
                    PositionId = x.PoId,
                    Position = x.Po.PoName,
                    HireDate = x.EmHiredate,
                    Phone = x.EmPhone
                }).ToListAsync();

            gridEmployees.SelectedIndex = gridEmployees.Items.Count > 0 ? 0 : -1;
            txtMessage.Text = gridEmployees.Items.Count == 0
                ? "該当する社員が見つかりませんでした。"
                : $"{gridEmployees.Items.Count}件が見つかりました。「選択した社員を編集」を押すと社員管理で開きます。";

            if (gridEmployees.SelectedIndex >= 0)
                Dispatcher.BeginInvoke(
                    System.Windows.Threading.DispatcherPriority.Loaded,
                    new Action(FocusSelectedEmployee));
        }

        private async Task SearchAsync(bool all)
        {
            await RunAsync(async () =>
            {
                using var db = new SalesManagementContext();
                await CheckAdminAsync(db);
                await InitializeAsync(db);

                if (all)
                {
                    txtSearchId.Clear();
                    txtSearchName.Clear();
                    cmbOffice.SelectedIndex = -1;
                    cmbPosition.SelectedIndex = -1;
                }

                string idPrefix = txtSearchId.Text.Trim();
                if (idPrefix.Any(ch => ch < '0' || ch > '9'))
                    throw new InvalidOperationException("検索する社員IDは半角数字で入力してください。");

                await LoadRowsAsync(db, idPrefix, txtSearchName.Text.Trim(),
                    cmbOffice.SelectedValue as int?, cmbPosition.SelectedValue as int?);
            });
        }

        private async void Search_Click(object sender, RoutedEventArgs e) => await SearchAsync(false);
        private async void List_Click(object sender, RoutedEventArgs e) => await SearchAsync(true);

        private async Task RequestEditAsync()
        {
            if (IsBusy) return;
            if (gridEmployees.SelectedItem is not EmployeeView.EmployeeRow row)
            {
                txtMessage.Text = "編集する社員を検索結果から選択してください。";
                return;
            }
            if (EditRequested == null)
            {
                txtMessage.Text = "社員管理画面との接続がありません。メニューから画面を開き直してください。";
                return;
            }

            int id = row.Id;
            await RunAsync(async () =>
            {
                using var db = new SalesManagementContext();
                await CheckAdminAsync(db);
                bool exists = await db.MEmployees.AsNoTracking()
                    .AnyAsync(x => x.EmId == id && x.EmFlag == 0);
                if (!exists)
                    throw new InvalidOperationException("対象社員が見つかりません。検索し直してください。");

                bool opened = await EditRequested.Invoke(id);
                if (!opened)
                    txtMessage.Text = "社員情報を開けませんでした。表示された内容を確認してください。";
            });
        }

        private async void Edit_Click(object sender, RoutedEventArgs e)
        {
            await RequestEditAsync();
        }

        private void FocusSelectedEmployee()
        {
            if (!IsLoaded || IsBusy ||
                gridEmployees.SelectedItem is not EmployeeView.EmployeeRow row ||
                gridEmployees.Columns.Count == 0)
                return;

            var column = gridEmployees.Columns[0];
            gridEmployees.ScrollIntoView(row, column);
            gridEmployees.UpdateLayout();
            gridEmployees.CurrentCell = new DataGridCellInfo(row, column);

            DependencyObject? element = column.GetCellContent(row);
            while (element != null && element is not DataGridCell)
                element = System.Windows.Media.VisualTreeHelper.GetParent(element);

            if (element is DataGridCell cell)
                Keyboard.Focus(cell);
        }

        private void Back_Click(object sender, RoutedEventArgs e)
        {
            if (CanLeave())
                BackRequested?.Invoke(this, EventArgs.Empty);
        }
    }
}
