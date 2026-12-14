using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using SoriAmp.Core;
using SoriAmp.Remote;

namespace SoriAmp.UI
{
    /// AI 연결: Claude Code·Codex에 SoriAmp의 MCP 서버를 등록하고 해제하는 창
    sealed class McpPanel : PanelForm
    {
        const int W = 540;

        /// 프로그램 하나의 줄
        sealed class AgentRow
        {
            public McpAgent Agent;
            public McpState? State;
            public readonly Label Status = Lbl("");
            public readonly Label Detail = new Label { AutoSize = false, AutoEllipsis = true, Dock = DockStyle.Fill, Font = SmallFont, ForeColor = SystemColors.GrayText, Margin = new Padding(3, 0, 3, 0) };
            public Button Add, Remove;
        }

        readonly List<AgentRow> rows;
        readonly ToolTip tip = new ToolTip();
        readonly Button refresh;
        readonly Label failText = Note("", Color.Firebrick);
        readonly TextBox failCommand = new TextBox { ReadOnly = true, Multiline = true, Width = W - 6, Height = 54, Font = new Font("Consolas", 9f) };
        readonly FlowLayoutPanel failBox;
        bool busy;

        public static new void Show() => Present("mcp", () => new McpPanel()).Refresh(null, () => null);

        static Label Note(string text, Color color) => new Label
        {
            Text = text, AutoSize = true, MaximumSize = new Size(W, 0), ForeColor = color, Margin = new Padding(3, 4, 3, 8),
        };

        static Label Line() => new Label { AutoSize = false, Width = W, Height = 2, BorderStyle = BorderStyle.Fixed3D, Margin = new Padding(3, 4, 3, 4) };

        McpPanel() : base("AI 연결 (MCP 등록)", W + 34, 300)
        {
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            var col = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(14) };
            col.Controls.Add(Note("등록하면 AI 프로그램에 말로 부탁해 SoriAmp의 재생과 유튜브 받기를 조작할 수 있음. 한 번 등록하면 모든 프로젝트에서 쓸 수 있음", SystemColors.ControlText));
            if (McpRegistry.IsTemporary)
                col.Controls.Add(Note("지금은 임시 위치에서 켜져 있어 등록할 수 없음. SoriAmp를 끝내고 압축을 푼 SoriAmp 폴더를 원하는 곳에 둔 뒤 그 폴더에서 켜서 등록해야 함", Color.Firebrick));
            rows = new[] { McpAgent.Claude, McpAgent.Codex }.Select(a => new AgentRow { Agent = a }).ToList();
            foreach (var r in rows)
            {
                r.Add = Btn("등록", () => Register(r));
                r.Remove = Btn("해제", () => Unregister(r));
                var g = new TableLayoutPanel { Width = W, Height = 52, ColumnCount = 3, RowCount = 2, Margin = new Padding(0) };
                g.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
                g.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
                g.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
                g.RowStyles.Add(new RowStyle(SizeType.Percent, 55));
                g.RowStyles.Add(new RowStyle(SizeType.Percent, 45));
                g.Controls.Add(Row(Lbl(McpSetup.Name(r.Agent), true), r.Status), 0, 0);
                g.Controls.Add(r.Detail, 0, 1);
                foreach (var (b, c) in new[] { (r.Add, 1), (r.Remove, 2) })
                {
                    b.Anchor = AnchorStyles.None;
                    g.Controls.Add(b, c, 0);
                    g.SetRowSpan(b, 2);
                }
                col.Controls.Add(Line());
                col.Controls.Add(g);
            }
            failBox = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, FlowDirection = FlowDirection.TopDown, WrapContents = false, Margin = new Padding(0), Visible = false };
            failBox.Controls.AddRange(new Control[]
            {
                Line(), failText, Note("PowerShell에서 아래 명령을 직접 실행해도 됨", SystemColors.GrayText), failCommand,
                Btn("명령 복사", () => { try { Clipboard.SetText(failCommand.Text); } catch (System.Runtime.InteropServices.ExternalException) { } }),
            });
            col.Controls.Add(failBox);
            col.Controls.Add(Line());
            col.Controls.Add(Note("이미 열려 있는 AI 대화에는 적용되지 않음. 등록한 뒤 새로 여는 대화부터 쓸 수 있음", SystemColors.GrayText));
            refresh = Btn("다시 확인", () => Refresh(null, () => null));
            var bottom = Row(refresh, Btn("닫기", Close));
            bottom.Anchor = AnchorStyles.Right;
            col.Controls.Add(bottom);
            Controls.Add(col);
            FormClosed += (s, e) => tip.Dispose();
        }

        // MARK: 상태

        /// 배경에서 일을 하고 상태를 다시 읽음. 일이 이유를 돌려주면 직접 할 명령(manual)과 함께 보여 줌
        void Refresh(string manual, Func<string> work)
        {
            if (busy) return;
            busy = true;
            failBox.Visible = false;
            UpdateRows();
            ThreadPool.QueueUserWorkItem(_ =>
            {
                string error;
                var states = new List<McpState>();
                try
                {
                    error = work();
                    states = rows.Select(r => McpRegistry.State(r.Agent)).ToList();
                }
                catch (Exception e)
                {
                    error = e.Message;
                }
                UIThread.Post(() =>
                {
                    if (IsDisposed) return;
                    busy = false;
                    for (int i = 0; i < states.Count; i++) rows[i].State = states[i];
                    if (error != null)
                    {
                        failText.Text = error;
                        failCommand.Text = manual ?? "";
                        failBox.Visible = true;
                    }
                    UpdateRows();
                });
            });
        }

        void UpdateRows()
        {
            refresh.Enabled = !busy;
            foreach (var r in rows)
            {
                string status = "확인 중…", detail = "";
                var color = SystemColors.GrayText;
                bool add = false, remove = false;
                r.Add.Text = "등록";
                if (!busy && r.State is McpState s)
                {
                    detail = s.Detail ?? "";
                    switch (s.Kind)
                    {
                        case McpStateKind.NotInstalled:
                            status = "설치 안 됨";
                            detail = McpSetup.Name(r.Agent) + "를 설치한 뒤 [다시 확인]을 누르면 등록할 수 있음";
                            break;
                        case McpStateKind.NotRegistered:
                            status = "등록 안 됨";
                            detail = McpRegistry.IsTemporary ? "" : "[등록]을 누르면 이 SoriAmp를 연결함";
                            add = true;
                            break;
                        case McpStateKind.Registered:
                            status = "등록됨";
                            detail = McpRegistry.App;
                            color = Color.ForestGreen;
                            remove = true;
                            break;
                        case McpStateKind.Different:
                            status = "다른 위치로 등록됨";
                            color = Color.Chocolate;
                            r.Add.Text = "바꾸기";
                            add = remove = true;
                            break;
                        case McpStateKind.Unknown:
                            status = "확인 못 함";
                            detail = detail.Replace("\n", " ");
                            color = Color.Firebrick;
                            break;
                    }
                }
                r.Status.Text = status;
                r.Status.ForeColor = color;
                r.Detail.Text = detail.Replace("&", "&&");
                tip.SetToolTip(r.Detail, detail);
                r.Add.Enabled = add && !McpRegistry.IsTemporary;
                r.Remove.Enabled = remove;
            }
        }

        // MARK: 버튼

        void Register(AgentRow r)
        {
            string name = McpSetup.Name(r.Agent);
            string manual = McpSetup.ShellLine(r.Agent, McpSetup.AddArgs(r.Agent, McpRegistry.App));
            if (r.State is McpState s && s.Kind == McpStateKind.Different)
            {
                if (!Confirm("등록 바꾸기", $"{name}의 soriamp 등록을 이 SoriAmp로 바꿉니다.\n\n지금 등록: {s.Detail}\n바꿀 등록: {McpRegistry.App} mcp")) return;
                // Claude Code는 있는 이름에 덮어쓰지 못함
                if (r.Agent == McpAgent.Claude) manual = McpSetup.ShellLine(r.Agent, McpSetup.RemoveArgs(r.Agent)) + "; " + manual;
            }
            Refresh(manual, () => McpRegistry.Register(r.Agent) is string e ? name + "에 등록하지 못함: " + e : null);
        }

        void Unregister(AgentRow r)
        {
            string name = McpSetup.Name(r.Agent);
            if (!Confirm("등록 해제", $"{name}에서 SoriAmp 등록을 해제합니다.\n새로 여는 대화부터 {name}가 SoriAmp를 조작할 수 없습니다. 언제든 다시 등록할 수 있습니다.")) return;
            Refresh(McpSetup.ShellLine(r.Agent, McpSetup.RemoveArgs(r.Agent)),
                () => McpRegistry.Unregister(r.Agent) is string e ? name + "에서 해제하지 못함: " + e : null);
        }

        bool Confirm(string title, string text) =>
            MessageBox.Show(this, text, title, MessageBoxButtons.OKCancel, MessageBoxIcon.Question) == DialogResult.OK;
    }
}
