using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.EntityFrameworkCore;

namespace SalesManagement_SysDev
{
    public partial class ProductSearchView : UserControl
    {
        private readonly int _loginEmployeeId;
        private bool _initialized;
        private List<MSmallClassification> _small = new();
        public bool IsBusy { get; private set; }
        public event EventHandler? BackRequested;
        public event Func<int, Task<bool>>? EditRequested;

        public ProductSearchView(int loginEmployeeId)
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

        private async Task RunAsync(Func<Task> action)
        {
            if (IsBusy) return;
            IsBusy = true; mainPanel.IsEnabled = false; txtMessage.Text = "処理中です…";
            try { await action(); }
            catch (InvalidOperationException ex) { txtMessage.Text = ex.Message; }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine(ex);
                txtMessage.Text = "検索に失敗しました。データベース接続と入力内容を確認してください。";
            }
            finally { IsBusy = false; mainPanel.IsEnabled = true; }
        }

        private async Task InitializeAsync(SalesManagementContext db)
        {
            if (_initialized) return;
            // Include hidden master names for finding active products that still refer to them.
            cmbMaker.ItemsSource = await db.MMakers.AsNoTracking().OrderBy(x => x.MaId).ToListAsync();
            cmbMajor.ItemsSource = await db.MMajorClassifications.AsNoTracking().OrderBy(x => x.McId).ToListAsync();
            _small = await db.MSmallClassifications.AsNoTracking().OrderBy(x => x.ScId).ToListAsync();
            cmbSmall.ItemsSource = _small;
            _initialized = true;
        }

        private async void View_Loaded(object sender, RoutedEventArgs e)
        {
            if (!_initialized)
                await SearchAsync(true);
        }

        private void Major_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (cmbSmall == null) return;
            cmbSmall.SelectedIndex = -1;
            cmbSmall.ItemsSource = cmbMajor.SelectedValue is int major
                ? _small.Where(x => x.McId == major).ToList() : _small;
        }

        private async Task SearchAsync(bool all)
        {
            await RunAsync(async () =>
            {
                using var db = new SalesManagementContext();
                await ProductView.CheckPermissionAsync(db, _loginEmployeeId);
                await InitializeAsync(db);

                if (all)
                {
                    txtSearchId.Clear();
                    txtSearchName.Clear();
                    cmbMaker.SelectedIndex = cmbMajor.SelectedIndex = cmbSmall.SelectedIndex = -1;
                }

                string prefix = txtSearchId.Text.Trim();
                if (prefix.Any(c => c < '0' || c > '9'))
                    throw new InvalidOperationException("商品IDは半角数字で入力してください。");

                var rows = await ProductView.Rows(db, prefix, txtSearchName.Text.Trim(),
                    cmbMaker.SelectedValue as int?, cmbMajor.SelectedValue as int?,
                    cmbSmall.SelectedValue as int?).ToListAsync();

                gridProducts.ItemsSource = rows;
                gridProducts.SelectedIndex = rows.Count > 0 ? 0 : -1;
                txtMessage.Text = rows.Count == 0
                    ? "該当する商品が見つかりませんでした。"
                    : $"{rows.Count}件が見つかりました。「選択した商品を編集」を押すと商品管理で開きます。";

                if (rows.Count > 0)
                    Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded,
                        new Action(FocusSelectedProduct));
            });
        }

        private async void Search_Click(object sender, RoutedEventArgs e) => await SearchAsync(false);
        private async void List_Click(object sender, RoutedEventArgs e) => await SearchAsync(true);

        private void FocusSelectedProduct()
        {
            if (!IsLoaded || IsBusy ||
                gridProducts.SelectedItem is not ProductView.ProductRow row ||
                gridProducts.Columns.Count == 0)
                return;

            var column = gridProducts.Columns[0];
            gridProducts.ScrollIntoView(row, column);
            gridProducts.UpdateLayout();
            gridProducts.CurrentCell = new DataGridCellInfo(row, column);

            DependencyObject? element = column.GetCellContent(row);
            while (element != null && element is not DataGridCell)
                element = System.Windows.Media.VisualTreeHelper.GetParent(element);

            if (element is DataGridCell cell)
                Keyboard.Focus(cell);
        }

        private async Task EditSelectedAsync()
        {
            if (IsBusy) return;
            if (gridProducts.SelectedItem is not ProductView.ProductRow row)
            { txtMessage.Text = "編集する商品を選択してください。"; return; }
            var handler = EditRequested;
            if (handler == null) { txtMessage.Text = "商品管理への接続が設定されていません。"; return; }
            await RunAsync(async () =>
            {
                using var db = new SalesManagementContext();
                await ProductView.CheckPermissionAsync(db, _loginEmployeeId);
                if (!await handler(row.Id)) txtMessage.Text = "商品を開けませんでした。対象の商品と接続を確認してください。";
            });
        }

        private async void Edit_Click(object sender, RoutedEventArgs e) => await EditSelectedAsync();

        private void Back_Click(object sender, RoutedEventArgs e)
        {
            if (CanLeave()) BackRequested?.Invoke(this, EventArgs.Empty);
        }
    }
}
