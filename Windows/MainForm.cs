using System;
using System.Collections.Generic;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;

namespace ARKworks
{
    sealed class MainForm : Form
    {
        TabControl tabs;
        TabPage tpClicker, tpMacros, tpKeys;

        CaptureBox clickHot;
        NumericUpDown cpsBox, delayBox;
        ComboBox buttonBox, presetBox;
        Button startBtn, stopBtn;
        bool applyingPreset;

        CaptureBox keysHot, keyBox;
        ComboBox modeBox;
        Panel clickPanel, holdPanel;
        NumericUpDown kRate, kDelay, kDown, kRepeat, hDur, hPause, hRepeat;
        Button kStart, kStop;

        MacroListControl list;
        Panel listHost, editPanel;
        Button newBtn, recordBtn, deleteActionBtn;
        TextBox nameBox;
        CaptureBox macroHot;
        NumericUpDown mRepeat, mSpeed;
        CheckBox mUsePos;
        Label recStatus, macrosHeader;
        ListView actionsView;
        List<Macro> macros = new List<Macro>();
        Macro editing;
        bool editingNew;
        bool recordingActive;

        Button masterBtn;
        Label statusLabel;
        System.Windows.Forms.Timer uiTimer;
        bool emergency;

        public MainForm()
        {
            Text = "EZclicker";
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            MinimizeBox = true;
            StartPosition = FormStartPosition.CenterScreen;
            Font = new Font("Segoe UI", 9f);
            ClientSize = new Size(350, 446);

            tabs = new TabControl();
            tabs.Location = new Point(4, 4);
            tabs.Size = new Size(342, 340);
            tpClicker = new TabPage("Clicker");
            tpMacros = new TabPage("Macros");
            tpKeys = new TabPage("Keys");
            tabs.TabPages.Add(tpClicker);
            tabs.TabPages.Add(tpMacros);
            tabs.TabPages.Add(tpKeys);
            Controls.Add(tabs);

            BuildClickerTab();
            BuildKeysTab();
            BuildMacrosTab();

            masterBtn = Btn(this, "", 12, 352, 326, 30, delegate { SetMaster(!Hooks.MasterOn); });
            statusLabel = new Label();
            statusLabel.Location = new Point(12, 388);
            statusLabel.Size = new Size(326, 20);
            statusLabel.TextAlign = ContentAlignment.MiddleCenter;
            statusLabel.Font = new Font("Segoe UI", 9f, FontStyle.Bold);
            Controls.Add(statusLabel);

            Label hint = new Label();
            hint.Text = "Double-tap Esc = emergency shut-off / stop recording.\r\nInput is paused while this window is in use.";
            hint.Location = new Point(12, 410);
            hint.Size = new Size(326, 32);
            hint.ForeColor = SystemColors.GrayText;
            hint.Font = new Font("Segoe UI", 7.5f);
            hint.TextAlign = ContentAlignment.TopCenter;
            Controls.Add(hint);

            Hooks.OnHotkey = delegate (string id) { BeginInvoke((MethodInvoker)delegate { HandleHotkey(id); }); };
            Hooks.OnEmergency = delegate { BeginInvoke((MethodInvoker)EmergencyStop); };
            Hooks.OnRecordStop = delegate { BeginInvoke((MethodInvoker)delegate { if (recordingActive) FinishRecording(); }); };
            KeyEngine.OnFinished = delegate { if (IsHandleCreated) BeginInvoke((MethodInvoker)RefreshUi); };
            MacroPlayer.OnFinished = delegate { if (IsHandleCreated) BeginInvoke((MethodInvoker)RefreshUi); };

            uiTimer = new System.Windows.Forms.Timer();
            uiTimer.Interval = 150;
            uiTimer.Tick += delegate { RefreshUi(); };
            uiTimer.Start();

            tabs.SelectedIndexChanged += delegate { Release(); };
            Deactivate += delegate { Release(); };
            Shown += delegate { Release(); };
            FormClosed += delegate { OnClosedCleanup(); };

            LoadAll();
            RebuildBindings();
            RefreshMacroList();
            RefreshUi();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Native.MainWindow = Handle;
        }

        void Release()
        {
            ActiveControl = null;
        }

        static Label Lbl(Control parent, string text, int x, int y)
        {
            Label l = new Label();
            l.Text = text;
            l.AutoSize = true;
            l.Location = new Point(x, y + 3);
            parent.Controls.Add(l);
            return l;
        }

        static NumericUpDown Num(Control parent, int min, int max, int val, int x, int y, int w)
        {
            NumericUpDown n = new NumericUpDown();
            n.Minimum = min; n.Maximum = max; n.Value = val;
            n.Location = new Point(x, y);
            n.Size = new Size(w, 24);
            parent.Controls.Add(n);
            return n;
        }

        static Button Btn(Control parent, string text, int x, int y, int w, int h, EventHandler click)
        {
            Button b = new Button();
            b.Text = text;
            b.Location = new Point(x, y);
            b.Size = new Size(w, h);
            b.Click += click;
            parent.Controls.Add(b);
            return b;
        }

        static CaptureBox Cap(Control parent, int mode, int x, int y, int w)
        {
            CaptureBox c = new CaptureBox(mode);
            c.Location = new Point(x, y);
            c.Size = new Size(w, 24);
            parent.Controls.Add(c);
            return c;
        }

        void BuildClickerTab()
        {
            TabPage p = tpClicker;
            Lbl(p, "Hotkey (click box, then press key / mouse button):", 12, 8);
            clickHot = Cap(p, 1, 12, 32, 236);
            clickHot.ValueChanged += delegate { RebuildBindings(); };
            Btn(p, "Clear", 254, 31, 60, 26, delegate { Hooks.CaptureMode = 0; clickHot.SetValue(null); RebuildBindings(); Release(); });

            Lbl(p, "Clicks/sec (1-999):", 12, 72);
            cpsBox = Num(p, 1, 999, 10, 124, 72, 56);
            cpsBox.ValueChanged += delegate { Clicker.Cps = (int)cpsBox.Value; if (!applyingPreset) presetBox.SelectedIndex = 0; };
            cpsBox.TextChanged += delegate
            {
                int v;
                if (int.TryParse(cpsBox.Text, out v) && v >= 1 && v <= 999) Clicker.Cps = v;
            };

            Lbl(p, "Delay (ms):", 196, 72);
            delayBox = Num(p, 0, 5000, 0, 262, 72, 58);
            delayBox.ValueChanged += delegate { Clicker.DelayMs = (int)delayBox.Value; if (!applyingPreset) presetBox.SelectedIndex = 0; };
            delayBox.TextChanged += delegate
            {
                int v;
                if (int.TryParse(delayBox.Text, out v) && v >= 0 && v <= 5000) Clicker.DelayMs = v;
            };

            Lbl(p, "Preset:", 12, 106);
            presetBox = new ComboBox();
            presetBox.DropDownStyle = ComboBoxStyle.DropDownList;
            presetBox.Items.AddRange(new object[] { "Custom", "BedWars (150 CPS)" });
            presetBox.SelectedIndex = 0;
            presetBox.Location = new Point(124, 106);
            presetBox.Size = new Size(196, 24);
            presetBox.SelectedIndexChanged += delegate
            {
                if (applyingPreset || presetBox.SelectedIndex != 1) return;
                applyingPreset = true;
                cpsBox.Value = 150; delayBox.Value = 0;
                applyingPreset = false;
            };
            p.Controls.Add(presetBox);

            Lbl(p, "Mouse button to click:", 12, 140);
            buttonBox = new ComboBox();
            buttonBox.DropDownStyle = ComboBoxStyle.DropDownList;
            buttonBox.Items.AddRange(new object[] { "Left", "Right", "Middle" });
            buttonBox.SelectedIndex = 0;
            buttonBox.Location = new Point(190, 140);
            buttonBox.Size = new Size(130, 24);
            buttonBox.SelectedIndexChanged += delegate { Clicker.ButtonIndex = buttonBox.SelectedIndex; };
            p.Controls.Add(buttonBox);

            startBtn = Btn(p, "Start", 12, 180, 150, 38, delegate { SetClicking(true); });
            stopBtn = Btn(p, "Stop", 170, 180, 150, 38, delegate { SetClicking(false); });
        }

        void BuildKeysTab()
        {
            TabPage p = tpKeys;
            Lbl(p, "Start/stop hotkey (click box, then press key / mouse button):", 12, 8);
            keysHot = Cap(p, 1, 12, 32, 236);
            keysHot.ValueChanged += delegate { RebuildBindings(); };
            Btn(p, "Clear", 254, 31, 60, 26, delegate { Hooks.CaptureMode = 0; keysHot.SetValue(null); RebuildBindings(); Release(); });

            Lbl(p, "Key to press:", 12, 70);
            keyBox = Cap(p, 2, 124, 70, 196);
            keyBox.ValueChanged += delegate { ApplyKeyParams(); };

            Lbl(p, "Mode:", 12, 102);
            modeBox = new ComboBox();
            modeBox.DropDownStyle = ComboBoxStyle.DropDownList;
            modeBox.Items.AddRange(new object[] { "Click (tap the key)", "Hold (keep it down)" });
            modeBox.SelectedIndex = 0;
            modeBox.Location = new Point(124, 102);
            modeBox.Size = new Size(196, 24);
            modeBox.SelectedIndexChanged += delegate { UpdateKeyModePanels(); ApplyKeyParams(); };
            p.Controls.Add(modeBox);

            clickPanel = new Panel();
            clickPanel.Location = new Point(12, 136);
            clickPanel.Size = new Size(310, 100);
            p.Controls.Add(clickPanel);
            Lbl(clickPanel, "Presses/sec (1-999):", 0, 0);
            kRate = Num(clickPanel, 1, 999, 10, 210, 0, 90);
            Lbl(clickPanel, "Delay between presses (ms):", 0, 26);
            kDelay = Num(clickPanel, 0, 60000, 0, 210, 26, 90);
            Lbl(clickPanel, "Key down time (ms):", 0, 52);
            kDown = Num(clickPanel, 0, 60000, 20, 210, 52, 90);
            Lbl(clickPanel, "Repeat (0 = until stopped):", 0, 78);
            kRepeat = Num(clickPanel, 0, 999999, 0, 210, 78, 90);

            holdPanel = new Panel();
            holdPanel.Location = new Point(12, 136);
            holdPanel.Size = new Size(310, 100);
            holdPanel.Visible = false;
            p.Controls.Add(holdPanel);
            Lbl(holdPanel, "Hold duration (ms, 0 = until stopped):", 0, 0);
            hDur = Num(holdPanel, 0, 3600000, 1000, 210, 0, 90);
            Lbl(holdPanel, "Pause between holds (ms):", 0, 26);
            hPause = Num(holdPanel, 0, 60000, 100, 210, 26, 90);
            Lbl(holdPanel, "Repeat (0 = until stopped):", 0, 52);
            hRepeat = Num(holdPanel, 0, 999999, 0, 210, 52, 90);

            EventHandler apply = delegate { ApplyKeyParams(); };
            kRate.ValueChanged += apply; kDelay.ValueChanged += apply; kDown.ValueChanged += apply; kRepeat.ValueChanged += apply;
            hDur.ValueChanged += apply; hPause.ValueChanged += apply; hRepeat.ValueChanged += apply;

            kStart = Btn(p, "Start", 12, 246, 150, 38, delegate { StartKeys(); });
            kStop = Btn(p, "Stop", 170, 246, 150, 38, delegate { KeyEngine.SetActive(false); RefreshUi(); });
        }

        void BuildMacrosTab()
        {
            TabPage p = tpMacros;
            macrosHeader = Lbl(p, "Your macros", 12, 8);
            newBtn = Btn(p, "+", 270, 6, 50, 28, delegate { OpenEditor(null); });
            newBtn.Font = new Font("Segoe UI", 12f, FontStyle.Bold);

            listHost = new Panel();
            listHost.Location = new Point(12, 40);
            listHost.Size = new Size(308, 254);
            listHost.BorderStyle = BorderStyle.FixedSingle;
            listHost.AutoScroll = true;
            listHost.BackColor = SystemColors.Window;
            p.Controls.Add(listHost);

            list = new MacroListControl();
            list.Location = new Point(0, 0);
            list.Width = 288;
            listHost.Controls.Add(list);
            list.PlayClicked += delegate (Macro m) { TogglePlay(m); };
            list.EditClicked += delegate (Macro m) { OpenEditor(m); };
            list.DeleteClicked += delegate (Macro m) { DeleteMacro(m); };

            editPanel = new Panel();
            editPanel.Location = new Point(0, 0);
            editPanel.Size = new Size(334, 312);
            editPanel.Visible = false;
            p.Controls.Add(editPanel);
            Panel e = editPanel;

            Lbl(e, "Name:", 12, 8);
            nameBox = new TextBox();
            nameBox.Location = new Point(76, 8);
            nameBox.Size = new Size(244, 24);
            e.Controls.Add(nameBox);

            Lbl(e, "Hotkey:", 12, 40);
            macroHot = Cap(e, 1, 76, 40, 184);
            Btn(e, "Clear", 266, 39, 54, 26, delegate { Hooks.CaptureMode = 0; macroHot.SetValue(null); Release(); });

            Lbl(e, "Repeat (0 = loop):", 12, 74);
            mRepeat = Num(e, 0, 999999, 1, 124, 74, 60);
            Lbl(e, "Speed %:", 198, 74);
            mSpeed = Num(e, 10, 1000, 100, 260, 74, 60);

            mUsePos = new CheckBox();
            mUsePos.Text = "Move cursor to recorded click positions";
            mUsePos.Location = new Point(12, 104);
            mUsePos.AutoSize = true;
            mUsePos.Checked = true;
            e.Controls.Add(mUsePos);

            recordBtn = Btn(e, "Record", 12, 132, 100, 28, delegate { ToggleRecord(); });
            recStatus = new Label();
            recStatus.Location = new Point(120, 138);
            recStatus.Size = new Size(204, 18);
            recStatus.ForeColor = SystemColors.GrayText;
            recStatus.Text = "Records keys and mouse buttons";
            e.Controls.Add(recStatus);

            actionsView = new ListView();
            actionsView.View = View.Details;
            actionsView.FullRowSelect = true;
            actionsView.HideSelection = false;
            actionsView.MultiSelect = true;
            actionsView.Columns.Add("Time", 60);
            actionsView.Columns.Add("Action", 222);
            actionsView.Location = new Point(12, 168);
            actionsView.Size = new Size(308, 100);
            e.Controls.Add(actionsView);

            deleteActionBtn = Btn(e, "Delete action", 12, 274, 100, 28, delegate { DeleteSelectedActions(); });
            Btn(e, "Save", 170, 274, 72, 28, delegate { SaveEditor(); });
            Btn(e, "Cancel", 248, 274, 72, 28, delegate { CancelEditor(); });
        }

        void UpdateKeyModePanels()
        {
            bool click = modeBox.SelectedIndex == 0;
            clickPanel.Visible = click;
            holdPanel.Visible = !click;
        }

        void ApplyKeyParams()
        {
            KeyEngine.Vk = keyBox.Value == null ? 0 : keyBox.Value.Vk;
            KeyEngine.Mode = modeBox.SelectedIndex;
            KeyEngine.Cps = (int)kRate.Value;
            KeyEngine.DelayMs = (int)kDelay.Value;
            KeyEngine.DownMs = (int)kDown.Value;
            KeyEngine.HoldMs = (int)hDur.Value;
            KeyEngine.PauseMs = (int)hPause.Value;
            KeyEngine.Repeat = modeBox.SelectedIndex == 0 ? (int)kRepeat.Value : (int)hRepeat.Value;
        }

        void StartKeys()
        {
            if (!Hooks.MasterOn) return;
            if (keyBox.Value == null)
            {
                MessageBox.Show(this, "Pick a key first: click the 'Key to press' box, then press the key.", "EZclicker");
                return;
            }
            ApplyKeyParams();
            KeyEngine.SetActive(true);
            RefreshUi();
        }

        void RebuildBindings()
        {
            List<Binding> l = new List<Binding>();
            if (clickHot != null && clickHot.Value != null) l.Add(new Binding("clicker", clickHot.Value));
            if (keysHot != null && keysHot.Value != null) l.Add(new Binding("keys", keysHot.Value));
            foreach (Macro m in macros)
                if (m.Key != null) l.Add(new Binding("macro:" + m.Id, m.Key));
            Hooks.Bindings = l.ToArray();
        }

        void HandleHotkey(string id)
        {
            if (id == "clicker") SetClicking(!Clicker.Active);
            else if (id == "keys")
            {
                if (KeyEngine.Active) { KeyEngine.SetActive(false); RefreshUi(); }
                else StartKeys();
            }
            else if (id.StartsWith("macro:"))
            {
                string mid = id.Substring(6);
                foreach (Macro m in macros) if (m.Id == mid) { TogglePlay(m); break; }
            }
        }

        void SetClicking(bool on)
        {
            if (on && !Hooks.MasterOn) return;
            if (on) emergency = false;
            Clicker.SetActive(on);
            RefreshUi();
        }

        void SetMaster(bool on)
        {
            Hooks.MasterOn = on;
            if (!on) StopEverything(); else emergency = false;
            RefreshUi();
        }

        void StopEverything()
        {
            Clicker.SetActive(false);
            KeyEngine.SetActive(false);
            MacroPlayer.Stop();
        }

        void EmergencyStop()
        {
            emergency = true;
            Hooks.MasterOn = false;
            StopEverything();
            Release();
            RefreshUi();
        }

        void TogglePlay(Macro m)
        {
            if (!Hooks.MasterOn || recordingActive) return;
            if (MacroPlayer.Running)
            {
                if (MacroPlayer.CurrentId == m.Id) MacroPlayer.Stop();
                return;
            }
            if (m.Events.Count == 0) return;
            MacroPlayer.Play(m);
            RefreshUi();
        }

        void RefreshMacroList()
        {
            list.Items = macros;
            list.Reload();
        }

        void DeleteMacro(Macro m)
        {
            if (MessageBox.Show(this, "Delete macro \"" + m.Name + "\"?", "EZclicker", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
            if (MacroPlayer.Running && MacroPlayer.CurrentId == m.Id) MacroPlayer.Stop();
            macros.Remove(m);
            Store.SaveMacros(macros);
            RebuildBindings();
            RefreshMacroList();
        }

        void OpenEditor(Macro m)
        {
            editingNew = (m == null);
            if (m == null)
            {
                editing = new Macro();
                editing.Name = "Macro " + (macros.Count + 1);
            }
            else editing = m.Clone();

            nameBox.Text = editing.Name;
            macroHot.SetValue(editing.Key);
            mRepeat.Value = Math.Min(mRepeat.Maximum, Math.Max(0, editing.Repeat));
            mSpeed.Value = Math.Min(mSpeed.Maximum, Math.Max(mSpeed.Minimum, editing.SpeedPct));
            mUsePos.Checked = editing.UsePos;
            recStatus.Text = "Records keys and mouse buttons";
            recordBtn.Text = "Record";
            RefreshActions();
            listHost.Visible = false;
            newBtn.Visible = false;
            macrosHeader.Visible = false;
            editPanel.Visible = true;
            editPanel.BringToFront();
            Release();
        }

        void RefreshActions()
        {
            actionsView.BeginUpdate();
            actionsView.Items.Clear();
            foreach (ActionRow r in Store.Describe(editing.Events))
            {
                ListViewItem it = new ListViewItem(r.Time);
                it.SubItems.Add(r.Text);
                it.Tag = r.Indices;
                actionsView.Items.Add(it);
            }
            actionsView.EndUpdate();
        }

        void DeleteSelectedActions()
        {
            HashSet<int> remove = new HashSet<int>();
            foreach (ListViewItem it in actionsView.SelectedItems)
                foreach (int i in (int[])it.Tag) remove.Add(i);
            if (remove.Count == 0) return;
            List<MacroEvent> keep = new List<MacroEvent>();
            for (int i = 0; i < editing.Events.Count; i++)
                if (!remove.Contains(i)) keep.Add(editing.Events[i]);
            editing.Events = keep;
            RefreshActions();
        }

        void ToggleRecord()
        {
            if (recordingActive) { FinishRecording(); return; }
            if (editing.Events.Count > 0 &&
                MessageBox.Show(this, "Recording replaces the current actions. Continue?", "EZclicker", MessageBoxButtons.YesNo) != DialogResult.Yes) return;
            MacroPlayer.Stop();
            recordingActive = true;
            recordBtn.Text = "Stop recording";
            recStatus.Text = "Recording... double-tap Esc to stop";
            Hooks.BeginRecording();
            Release();
        }

        void FinishRecording()
        {
            recordingActive = false;
            editing.Events = Hooks.EndRecording();
            recordBtn.Text = "Record";
            recStatus.Text = editing.Events.Count + " events recorded";
            RefreshActions();
        }

        void SaveEditor()
        {
            if (recordingActive) FinishRecording();
            string name = nameBox.Text.Trim();
            if (name.Length == 0) name = "Macro " + (macros.Count + 1);
            editing.Name = name;
            editing.Key = macroHot.Value;
            editing.Repeat = (int)mRepeat.Value;
            editing.SpeedPct = (int)mSpeed.Value;
            editing.UsePos = mUsePos.Checked;

            if (editingNew) macros.Add(editing);
            else
            {
                for (int i = 0; i < macros.Count; i++)
                    if (macros[i].Id == editing.Id) { macros[i] = editing; break; }
            }
            Store.SaveMacros(macros);
            RebuildBindings();
            CloseEditor();
        }

        void CancelEditor()
        {
            if (recordingActive) { recordingActive = false; Hooks.EndRecording(); }
            CloseEditor();
        }

        void CloseEditor()
        {
            editPanel.Visible = false;
            listHost.Visible = true;
            newBtn.Visible = true;
            macrosHeader.Visible = true;
            editing = null;
            RefreshMacroList();
            Release();
        }

        void RefreshUi()
        {
            bool master = Hooks.MasterOn;
            masterBtn.Text = master ? "Master switch: ON  (click to turn everything OFF)" : "Master switch: OFF  (click to turn ON)";
            masterBtn.ForeColor = master ? Color.DarkGreen : Color.Firebrick;
            startBtn.Enabled = master && !Clicker.Active;
            stopBtn.Enabled = Clicker.Active;
            kStart.Enabled = master && !KeyEngine.Active;
            kStop.Enabled = KeyEngine.Active;
            newBtn.Enabled = !recordingActive;

            string running = MacroPlayer.Running ? MacroPlayer.CurrentId : null;
            if (list.RunningId != running) { list.RunningId = running; list.Invalidate(); }

            if (!master)
            {
                statusLabel.ForeColor = Color.Firebrick;
                statusLabel.Text = emergency ? "EMERGENCY STOP - turned OFF" : "OFF - hotkeys and automation disabled";
                return;
            }
            if (recordingActive)
            {
                statusLabel.ForeColor = Color.DarkOrange;
                statusLabel.Text = "RECORDING - double-tap Esc to stop";
                return;
            }

            List<string> parts = new List<string>();
            if (Clicker.Active)
                parts.Add(Clicker.OverWindow ? "Clicker paused" : "Clicker " + Clicker.EffectiveCps.ToString("0.#") + "/s");
            if (KeyEngine.Active)
                parts.Add(KeyEngine.Paused ? "Keys paused" : (KeyEngine.Mode == 0 ? "Keys " + KeyEngine.EffectiveCps.ToString("0.#") + "/s" : "Keys holding"));
            if (MacroPlayer.Running)
            {
                string nm = "Macro";
                foreach (Macro m in macros) if (m.Id == MacroPlayer.CurrentId) { nm = m.Name; break; }
                parts.Add(MacroPlayer.Waiting ? "Macro waiting (switch windows)" : nm + " playing");
            }
            if (parts.Count == 0)
            {
                statusLabel.ForeColor = SystemColors.ControlText;
                statusLabel.Text = "Idle";
            }
            else
            {
                statusLabel.ForeColor = Color.DarkGreen;
                statusLabel.Text = string.Join("  |  ", parts.ToArray());
            }
        }

        void LoadAll()
        {
            Dictionary<string, string> d = Store.LoadSettings();
            int v;
            v = Store.GetInt(d, "cps", 10); if (v >= 1 && v <= 999) cpsBox.Value = v;
            v = Store.GetInt(d, "delay", 0); if (v >= 0 && v <= 5000) delayBox.Value = v;
            v = Store.GetInt(d, "button", 0); if (v >= 0 && v <= 2) buttonBox.SelectedIndex = v;
            string s;
            if (d.TryGetValue("clickhot", out s)) clickHot.SetValue(Hotkey.Parse(s));
            if (d.TryGetValue("keyshot", out s)) keysHot.SetValue(Hotkey.Parse(s));
            if (d.TryGetValue("keykey", out s)) { Hotkey k = Hotkey.Parse(s); if (k != null && k.Mouse == 0) keyBox.SetValue(k); }
            v = Store.GetInt(d, "kmode", 0); if (v == 0 || v == 1) modeBox.SelectedIndex = v;
            SetNum(kRate, Store.GetInt(d, "krate", 10));
            SetNum(kDelay, Store.GetInt(d, "kdelay", 0));
            SetNum(kDown, Store.GetInt(d, "kdown", 20));
            SetNum(kRepeat, Store.GetInt(d, "krepeat", 0));
            SetNum(hDur, Store.GetInt(d, "hdur", 1000));
            SetNum(hPause, Store.GetInt(d, "hpause", 100));
            SetNum(hRepeat, Store.GetInt(d, "hrepeat", 0));
            presetBox.SelectedIndex = 0;
            UpdateKeyModePanels();
            ApplyKeyParams();
            macros = Store.LoadMacros();
        }

        static void SetNum(NumericUpDown n, int v)
        {
            if (v >= n.Minimum && v <= n.Maximum) n.Value = v;
        }

        void SaveSettings()
        {
            Dictionary<string, string> d = new Dictionary<string, string>();
            d["cps"] = ((int)cpsBox.Value).ToString();
            d["delay"] = ((int)delayBox.Value).ToString();
            d["button"] = buttonBox.SelectedIndex.ToString();
            if (clickHot.Value != null) d["clickhot"] = clickHot.Value.Serialize();
            if (keysHot.Value != null) d["keyshot"] = keysHot.Value.Serialize();
            if (keyBox.Value != null) d["keykey"] = keyBox.Value.Serialize();
            d["kmode"] = modeBox.SelectedIndex.ToString();
            d["krate"] = ((int)kRate.Value).ToString();
            d["kdelay"] = ((int)kDelay.Value).ToString();
            d["kdown"] = ((int)kDown.Value).ToString();
            d["krepeat"] = ((int)kRepeat.Value).ToString();
            d["hdur"] = ((int)hDur.Value).ToString();
            d["hpause"] = ((int)hPause.Value).ToString();
            d["hrepeat"] = ((int)hRepeat.Value).ToString();
            Store.SaveSettings(d);
        }

        void OnClosedCleanup()
        {
            SaveSettings();
            StopEverything();
            Thread.Sleep(120);
            Clicker.Shutdown();
            KeyEngine.Shutdown();
            Hooks.Stop();
        }
    }

    static class Program
    {
        [STAThread]
        static void Main()
        {
            bool created;
            using (Mutex m = new Mutex(true, "ARKworks.AutoClicker.SingleInstance", out created))
            {
                if (!created) return;
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Native.DisablePowerThrottling();
                Clicker.Start();
                KeyEngine.Start();
                Hooks.Start();
                Application.Run(new MainForm());
            }
        }
    }
}
