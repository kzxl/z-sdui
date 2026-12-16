using System.Collections.Generic;
using Sdui.Contracts;

namespace SduiPoC.WinForms
{
    /// <summary>
    /// Kết quả một lần submit form, dùng chung giữa FormDialog và ShellForm.
    /// </summary>
    public sealed class FormSubmitResult
    {
        public bool Success { get; set; }
        public string Message { get; set; }
        public string ErrorCode { get; set; }
        public bool CloseDialog { get; set; }
        public ActionResponse Response { get; set; }
        public Dictionary<string, string> FieldErrors { get; private set; }

        public FormSubmitResult()
        {
            FieldErrors = new Dictionary<string, string>();
        }
    }
}
