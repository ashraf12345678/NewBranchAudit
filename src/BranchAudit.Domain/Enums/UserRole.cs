namespace BranchAudit.Domain.Enums;

public enum UserRole
{
    Supervisor = 1,          // مشرف: يعمل زيارات ويملأ الـ Audits
    BranchManager = 2,       // مدير فرع: يتابع تذاكر فرعه
    QualityManager = 3,      // مدير جودة: يدير الأسئلة ويشوف الداشبورد الشامل

    // 2026-09-16: صلاحيات إدارية كاملة زي QualityManager (نفس الـ policies بالظبط — راجع
    // Program.cs)، بالإضافة لإمكانية إدارة قسم (ManagedDepartmentId) زي أي موظف تاني. الفكرة إن
    // مدير التشغيل/مدير الصيانة يبقوا المديرين الطبيعيين لقسمي "فريق التشغيل"/"فريق الصيانة"،
    // من غير ما نقيّد صلاحياتهم الإدارية التانية.
    OperationsManager = 4,   // مدير التشغيل
    MaintenanceManager = 5,  // مدير الصيانة

    // 2026-09-16: دور تنفيذي للعرض فقط — يشوف لوحة الرئيسية الشاملة (كل الفروع/التذاكر) بس من
    // غير أي صلاحية تعديل أو اعتماد أو إنشاء. راجع Policies.ViewExecutiveDashboard.
    CEO = 6,                 // الرئيس التنفيذي

    // 2026-09-19: دور إداري ضيّق النطاق — شغله الوحيد إدارة منطقة الإدارة (الفروع/الموظفون/
    // المشرفون/الأقسام/الأسئلة والقوالب) عن طريق Policies.ManageBranches/ManageEmployees/
    // ManageSupervisors/ManageDepartments/ManageTemplates/ViewAdminHub بالظبط زي QualityManager،
    // لكن من غير أي حاجة تانية QualityManager بياخدها (مفيش Dashboard/Home، مفيش اعتماد/رفض
    // تذاكر، مفيش تقارير تدقيق). راجع Program.cs's adminAreaRoles.
    SystemAdmin = 7           // مسؤول النظام
}
