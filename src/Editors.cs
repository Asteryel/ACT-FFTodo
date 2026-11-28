using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace FFTodo
{
    /// <summary>할일 목록 편집기 (체크 표시 여부 + 내용, 순서 이동/추가/삭제)</summary>
    public class TaskListEditor : UserControl
    {
        private readonly DataGridView grid;

        public TaskListEditor()
        {
            grid = new DataGridView
            {
                Dock = DockStyle.Fill,
                AllowUserToAddRows = true,
                AllowUserToDeleteRows = true,
                AllowUserToResizeRows = false,
                RowHeadersWidth = 24,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                MultiSelect = false,
                EditMode = DataGridViewEditMode.EditOnEnter,
                BackgroundColor = SystemColors.Window,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
            };
            var chk = new DataGridViewCheckBoxColumn { HeaderText = "체크", Width = 44, AutoSizeMode = DataGridViewAutoSizeColumnMode.None, ToolTipText = "해제하면 체크박스 없이 텍스트만 표시 (메모용)" };
            var txt = new DataGridViewTextBoxColumn { HeaderText = "내용 (빈 줄에 입력하면 추가)", AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill };
            grid.Columns.Add(chk); grid.Columns.Add(txt);
            grid.DefaultValuesNeeded += (s, e) => e.Row.Cells[0].Value = true;

            var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 30, FlowDirection = FlowDirection.LeftToRight, Padding = new Padding(0, 2, 0, 0) };
            bar.Controls.Add(MkBtn("▲ 위로", (s, e) => MoveRow(-1)));
            bar.Controls.Add(MkBtn("▼ 아래로", (s, e) => MoveRow(1)));
            bar.Controls.Add(MkBtn("✕ 삭제", (s, e) => DeleteSelected()));

            Controls.Add(grid);
            Controls.Add(bar);
        }

        internal static Button MkBtn(string text, EventHandler onClick, int width = 0)
        {
            var b = new Button { Text = text, AutoSize = width == 0, Height = 24, Margin = new Padding(0, 0, 4, 0) };
            if (width > 0) b.Width = width;
            b.Click += onClick;
            return b;
        }

        public void SetItems(IEnumerable<TaskItem> items)
        {
            grid.Rows.Clear();
            foreach (var it in items ?? Enumerable.Empty<TaskItem>())
                grid.Rows.Add(it.Checkable, it.Text);
        }

        public List<TaskItem> GetItems()
        {
            grid.EndEdit();
            var list = new List<TaskItem>();
            var seen = new HashSet<string>();
            foreach (DataGridViewRow r in grid.Rows)
            {
                if (r.IsNewRow) continue;
                var text = (r.Cells[1].Value as string ?? "").Trim();
                if (text.Length == 0 || !seen.Add(text)) continue;
                bool chk = !(r.Cells[0].Value is bool b) || b;
                list.Add(new TaskItem(text, chk));
            }
            return list;
        }

        private void MoveRow(int dir)
        {
            grid.EndEdit();
            var row = grid.CurrentRow;
            if (row == null || row.IsNewRow) return;
            int i = row.Index, j = i + dir;
            int last = grid.Rows.Count - (grid.AllowUserToAddRows ? 2 : 1);
            if (j < 0 || j > last) return;
            var vals = new object[] { row.Cells[0].Value, row.Cells[1].Value };
            grid.Rows.RemoveAt(i);
            grid.Rows.Insert(j, vals);
            grid.CurrentCell = grid.Rows[j].Cells[1];
        }

        private void DeleteSelected()
        {
            grid.EndEdit();
            var row = grid.CurrentRow;
            if (row == null || row.IsNewRow) return;
            grid.Rows.Remove(row);
        }
    }

    /// <summary>수치 카운터 편집기</summary>
    public class CounterEditor : UserControl
    {
        private readonly DataGridView grid;

        public CounterEditor()
        {
            grid = new DataGridView
            {
                Dock = DockStyle.Fill,
                AllowUserToAddRows = true,
                AllowUserToDeleteRows = true,
                AllowUserToResizeRows = false,
                RowHeadersWidth = 24,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                MultiSelect = false,
                EditMode = DataGridViewEditMode.EditOnEnter,
                BackgroundColor = SystemColors.Window,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
            };
            grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "id", Visible = false });
            grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "label", HeaderText = "이름", FillWeight = 40 });
            grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "cur", HeaderText = "현재값", FillWeight = 14 });
            grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "target", HeaderText = "목표값", FillWeight = 14 });
            grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "steps", HeaderText = "버튼 (쉼표 구분, 예: 10, 100, -10)", FillWeight = 32 });
            grid.DefaultValuesNeeded += (s, e) =>
            {
                e.Row.Cells["id"].Value = Util.NewId();
                e.Row.Cells["cur"].Value = "0";
                e.Row.Cells["target"].Value = "100";
                e.Row.Cells["steps"].Value = "10, -10";
            };

            var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 30, Padding = new Padding(0, 2, 0, 0) };
            bar.Controls.Add(TaskListEditor.MkBtn("▲ 위로", (s, e) => MoveRow(-1)));
            bar.Controls.Add(TaskListEditor.MkBtn("▼ 아래로", (s, e) => MoveRow(1)));
            bar.Controls.Add(TaskListEditor.MkBtn("✕ 삭제", (s, e) => { grid.EndEdit(); var r = grid.CurrentRow; if (r != null && !r.IsNewRow) grid.Rows.Remove(r); }));
            bar.Controls.Add(TaskListEditor.MkBtn("현재값 0으로", (s, e) => { grid.EndEdit(); var r = grid.CurrentRow; if (r != null && !r.IsNewRow) r.Cells["cur"].Value = "0"; }));

            Controls.Add(grid);
            Controls.Add(bar);
        }

        public void SetItems(IEnumerable<CounterDef> items, Func<CounterDef, int> current)
        {
            grid.Rows.Clear();
            foreach (var c in items)
                grid.Rows.Add(c.Id, c.Label, current(c).ToString(), c.Target.ToString(), c.Steps);
        }

        public List<(CounterDef def, int current)> GetItems()
        {
            grid.EndEdit();
            var list = new List<(CounterDef, int)>();
            foreach (DataGridViewRow r in grid.Rows)
            {
                if (r.IsNewRow) continue;
                var label = (Convert.ToString(r.Cells["label"].Value) ?? "").Trim();
                if (label.Length == 0) continue;
                int.TryParse(Convert.ToString(r.Cells["cur"].Value), out int cur);
                int.TryParse(Convert.ToString(r.Cells["target"].Value), out int target);
                var id = Convert.ToString(r.Cells["id"].Value);
                if (string.IsNullOrEmpty(id)) id = Util.NewId();
                list.Add((new CounterDef { Id = id, Label = label, Target = target, Steps = (Convert.ToString(r.Cells["steps"].Value) ?? "").Trim() }, cur));
            }
            return list;
        }

        private void MoveRow(int dir)
        {
            grid.EndEdit();
            var row = grid.CurrentRow;
            if (row == null || row.IsNewRow) return;
            int i = row.Index, j = i + dir;
            if (j < 0 || j > grid.Rows.Count - 2) return;
            var vals = row.Cells.Cast<DataGridViewCell>().Select(c => c.Value).ToArray();
            grid.Rows.RemoveAt(i);
            grid.Rows.Insert(j, vals);
            grid.CurrentCell = grid.Rows[j].Cells["label"];
        }
    }
}

