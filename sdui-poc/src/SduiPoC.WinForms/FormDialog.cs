using System;
using System.Collections.Generic;
using System.Drawing;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;
using Sdui.Contracts;

namespace SduiPoC.WinForms
{
    /// <summary>
    /// Form dialog được dựng động từ forms[formId].fields trong UI Definition.
    /// Đây là phiên bản dùng control chuẩn WinForms (TextBox, ComboBox, Button);
    /// bản DevExpress thay tương ứng bằng TextEdit, LookUpEdit, SimpleButton,
    /// XtraForm và DXErrorProvider.
    /// </summary>
    public sealed class FormDialog : Form
    {
        private readonly UiFormDefinition _formDef;
        private readonly bool _isEdit;
        private readonly Func<Dictionary<string, string>, Task<FormSubmitResult>> _submit;
        private readonly Dictionary<string, Control> _inputs = new Dictionary<string, Control>();
        private readonly Dictionary<string, Label> _errorLabels = new Dictionary<string, Label>();
        private readonly Label _statusLabel;
        private readonly Button _saveButton;
        private readonly Button _cancelButton;

        public FormSubmitResult LastResult { get; private set; }

        public FormDialog(
            UiFormDefinition formDef,
            Dictionary<string, string> record,
            bool isEdit,
            Dictionary<string, List<LookupItem>> lookups,
            Func<Dictionary<string, string>, Task<FormSubmitResult>> submit)
        {
            _formDef = formDef;
            _isEdit = isEdit;
            _submit = submit;

            Text = (string.IsNullOrEmpty(formDef.Title) ? formDef.Id : formDef.Title) + " - " + (isEdit ? "Cập nhật" : "Thêm mới");
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MinimizeBox = false;
            MaximizeBox = false;
            ShowInTaskbar = false;
            Font = new Font("Segoe UI", 9F);
            BackColor = Color.White;

            int fieldCount = formDef.Fields != null ? formDef.Fields.Count : 0;
            int height = 150 + Math.Max(1, fieldCount) * 52;
            if (height > 680) height = 680;
            ClientSize = new Size(780, height);

            var layout = new TableLayoutPanel();
            layout.Dock = DockStyle.Fill;
            layout.ColumnCount = 3;
            layout.Padding = new Padding(16, 14, 16, 8);
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 160F));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 230F));

            int row = 0;
            if (formDef.Fields != null)
            {
                foreach (var field in formDef.Fields)
                {
                    layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 46F));

                    var label = new Label();
                    label.Text = field.Label + (field.Required ? " *" : string.Empty);
                    label.AutoSize = true;
                    label.Anchor = AnchorStyles.Left;
                    label.Font = new Font("Segoe UI", 9F, FontStyle.Bold);

                    Control input = BuildInput(field, record, isEdit, lookups);
                    input.Anchor = AnchorStyles.Left | AnchorStyles.Right;

                    var errorLabel = new Label();
                    errorLabel.Text = string.Empty;
                    errorLabel.ForeColor = Color.FromArgb(185, 28, 28);
                    errorLabel.AutoSize = false;
                    errorLabel.Dock = DockStyle.Fill;
                    errorLabel.TextAlign = ContentAlignment.MiddleLeft;
                    errorLabel.Font = new Font("Segoe UI", 8.5F);

                    layout.Controls.Add(label, 0, row);
                    layout.Controls.Add(input, 1, row);
                    layout.Controls.Add(errorLabel, 2, row);

                    _inputs[field.Field] = input;
                    _errorLabels[field.Field] = errorLabel;
                    row++;
                }
            }

            // ---- Footer buttons -----------------------------------------
            var footer = new FlowLayoutPanel();
            footer.Dock = DockStyle.Bottom;
            footer.Height = 50;
            footer.FlowDirection = FlowDirection.RightToLeft;
            footer.WrapContents = false;
            footer.BackColor = Color.FromArgb(248, 250, 252);
            footer.Padding = new Padding(12, 9, 12, 9);

            _saveButton = new Button();
            _saveButton.Text = "Lưu";
            _saveButton.Width = 96;
            _saveButton.Height = 30;
            _saveButton.FlatStyle = FlatStyle.Flat;
            _saveButton.BackColor = Color.FromArgb(29, 78, 216);
            _saveButton.ForeColor = Color.White;
            _saveButton.FlatAppearance.BorderColor = Color.FromArgb(29, 78, 216);
            _saveButton.UseVisualStyleBackColor = false;
            _saveButton.Click += async delegate(object s, EventArgs e)
            {
                try { await SaveAsync(); }
                catch (Exception ex)
                {
                    SetBusy(false, "Lỗi không mong đợi: " + ex.Message, true);
                }
            };

            _cancelButton = new Button();
            _cancelButton.Text = "Hủy";
            _cancelButton.Width = 82;
            _cancelButton.Height = 30;
            _cancelButton.DialogResult = DialogResult.Cancel;

            footer.Controls.Add(_saveButton);
            footer.Controls.Add(_cancelButton);

            // ---- Status label -------------------------------------------
            _statusLabel = new Label();
            _statusLabel.Dock = DockStyle.Bottom;
            _statusLabel.Height = 26;
            _statusLabel.TextAlign = ContentAlignment.MiddleLeft;
            _statusLabel.Padding = new Padding(16, 0, 12, 0);
            _statusLabel.ForeColor = Color.FromArgb(71, 85, 105);
            _statusLabel.BackColor = Color.FromArgb(248, 250, 252);
            _statusLabel.Text = string.Empty;

            // Thứ tự add: layout (Fill) trước, rồi status, rồi footer.
            Controls.Add(layout);
            Controls.Add(_statusLabel);
            Controls.Add(footer);

            AcceptButton = _saveButton;
            CancelButton = _cancelButton;
        }

        // -----------------------------------------------------------------
        // Tạo control theo component đã đăng ký
        // -----------------------------------------------------------------
        private Control BuildInput(UiFormField field, Dictionary<string, string> record, bool isEdit, Dictionary<string, List<LookupItem>> lookups)
        {
            string current;
            record.TryGetValue(field.Field, out current);
            if (current == null) current = string.Empty;

            if (field.Component == "select")
            {
                var combo = new ComboBox();
                combo.DropDownStyle = ComboBoxStyle.DropDownList;
                combo.FlatStyle = FlatStyle.Flat;
                var items = new List<ComboItem>();
                items.Add(new ComboItem { Value = string.Empty, Label = "-- Chọn --" });
                if (field.Options != null)
                {
                    foreach (var option in field.Options)
                    {
                        items.Add(new ComboItem { Value = option.Value ?? string.Empty, Label = string.IsNullOrEmpty(option.Label) ? option.Value : option.Label });
                    }
                }
                combo.DisplayMember = "Label";
                combo.ValueMember = "Value";
                combo.DataSource = items;
                SelectComboValue(combo, current);
                return combo;
            }

            if (field.Component == "lookUp")
            {
                var combo = new ComboBox();
                combo.DropDownStyle = ComboBoxStyle.DropDownList;
                combo.FlatStyle = FlatStyle.Flat;
                var items = new List<ComboItem>();
                items.Add(new ComboItem { Value = string.Empty, Label = "-- Chọn --" });
                List<LookupItem> lookupItems;
                if (!string.IsNullOrEmpty(field.DataSource) && lookups.TryGetValue(field.DataSource, out lookupItems) && lookupItems != null)
                {
                    foreach (var item in lookupItems)
                    {
                        items.Add(new ComboItem { Value = item.Id ?? string.Empty, Label = item.Name ?? string.Empty });
                    }
                }
                combo.DisplayMember = "Label";
                combo.ValueMember = "Value";
                combo.DataSource = items;
                SelectComboValue(combo, current);
                return combo;
            }

            // Mặc định: textField
            var textBox = new TextBox();
            textBox.Text = current;
            textBox.BorderStyle = BorderStyle.FixedSingle;
            if (isEdit && field.ReadOnlyOnEdit)
            {
                textBox.ReadOnly = true;
                textBox.BackColor = Color.FromArgb(241, 245, 249);
            }
            return textBox;
        }

        private static void SelectComboValue(ComboBox combo, string value)
        {
            var items = combo.DataSource as List<ComboItem>;
            if (items == null) { combo.SelectedIndex = -1; return; }
            for (int i = 0; i < items.Count; i++)
            {
                if (string.Equals(items[i].Value ?? string.Empty, value ?? string.Empty, StringComparison.Ordinal))
                {
                    combo.SelectedIndex = i;
                    return;
                }
            }
            combo.SelectedIndex = -1;
        }

        // -----------------------------------------------------------------
        // Thu thập & validate phía client (chỉ cho UX; server vẫn validate)
        // -----------------------------------------------------------------
        private Dictionary<string, string> CollectValues()
        {
            var values = new Dictionary<string, string>();
            if (_formDef.Fields == null) return values;
            foreach (var field in _formDef.Fields)
            {
                Control input;
                if (!_inputs.TryGetValue(field.Field, out input))
                {
                    values[field.Field] = string.Empty;
                    continue;
                }
                var combo = input as ComboBox;
                if (combo != null)
                {
                    var selected = combo.SelectedItem as ComboItem;
                    values[field.Field] = selected != null ? (selected.Value ?? string.Empty) : string.Empty;
                }
                else
                {
                    values[field.Field] = input.Text ?? string.Empty;
                }
            }
            return values;
        }

        private Dictionary<string, string> ClientValidate(Dictionary<string, string> values)
        {
            var errors = new Dictionary<string, string>();
            if (_formDef.Fields == null) return errors;

            foreach (var field in _formDef.Fields)
            {
                string raw;
                values.TryGetValue(field.Field, out raw);
                string value = raw != null ? raw.Trim() : string.Empty;

                if (field.Required && value.Length == 0)
                {
                    errors[field.Field] = field.Label + " là bắt buộc.";
                    continue;
                }
                if (value.Length == 0 || field.Validators == null) continue;

                foreach (var rule in field.Validators)
                {
                    if (rule.Rule == "maxLength")
                    {
                        int max;
                        if (int.TryParse(rule.Value, out max) && value.Length > max)
                        {
                            errors[field.Field] = !string.IsNullOrEmpty(rule.Message)
                                ? rule.Message
                                : (field.Label + " tối đa " + max + " ký tự.");
                        }
                    }
                    else if (rule.Rule == "pattern")
                    {
                        try
                        {
                            if (!Regex.IsMatch(value, rule.Value ?? string.Empty))
                            {
                                errors[field.Field] = !string.IsNullOrEmpty(rule.Message)
                                    ? rule.Message
                                    : (field.Label + " không đúng định dạng.");
                            }
                        }
                        catch (ArgumentException)
                        {
                            // Pattern đã được publish gate kiểm tra; bỏ qua nếu không hợp lệ.
                        }
                    }
                }
            }
            return errors;
        }

        private void ClearErrors()
        {
            foreach (var pair in _errorLabels) pair.Value.Text = string.Empty;
        }

        private void ShowFieldErrors(Dictionary<string, string> errors)
        {
            ClearErrors();
            if (errors == null) return;
            foreach (var pair in errors)
            {
                Label label;
                if (_errorLabels.TryGetValue(pair.Key, out label)) label.Text = pair.Value;
            }
        }

        private void SetBusy(bool busy, string status, bool isError)
        {
            _saveButton.Enabled = !busy;
            _cancelButton.Enabled = !busy;
            _saveButton.Text = busy ? "Đang lưu..." : "Lưu";
            _statusLabel.Text = status ?? string.Empty;
            _statusLabel.ForeColor = isError ? Color.FromArgb(185, 28, 28) : Color.FromArgb(71, 85, 105);
        }

        // -----------------------------------------------------------------
        // Submit
        // -----------------------------------------------------------------
        private async Task SaveAsync()
        {
            ClearErrors();
            var values = CollectValues();
            var clientErrors = ClientValidate(values);
            if (clientErrors.Count > 0)
            {
                ShowFieldErrors(clientErrors);
                SetBusy(false, "Dữ liệu không hợp lệ.", true);
                return;
            }

            SetBusy(true, "Đang lưu...", false);
            FormSubmitResult result;
            try
            {
                result = await _submit(values);
            }
            catch (Exception ex)
            {
                result = new FormSubmitResult();
                result.Success = false;
                result.Message = ex.Message;
            }

            LastResult = result;
            if (result == null)
            {
                SetBusy(false, string.Empty, false);
                return;
            }
            if (result.Success)
            {
                DialogResult = DialogResult.OK;
                Close();
                return;
            }
            if (result.CloseDialog)
            {
                DialogResult = DialogResult.Abort;
                Close();
                return;
            }

            SetBusy(false, result.Message ?? "Không thể lưu.", true);
            if (result.FieldErrors != null && result.FieldErrors.Count > 0)
            {
                ShowFieldErrors(result.FieldErrors);
            }
            else if (!string.IsNullOrEmpty(result.Message))
            {
                MessageBox.Show(this, result.Message, "Không thể lưu", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private sealed class ComboItem
        {
            public string Value { get; set; }
            public string Label { get; set; }
        }
    }
}
