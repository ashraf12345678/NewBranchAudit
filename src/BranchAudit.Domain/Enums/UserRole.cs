namespace BranchAudit.Domain.Enums;

public enum UserRole
{
    Supervisor = 1,      // مشرف: يعمل زيارات ويملأ الـ Audits
    BranchManager = 2,   // مدير فرع: يتابع تذاكر فرعه
    QualityManager = 3   // مدير جودة: يدير الأسئلة ويشوف الداشبورد الشامل
}
