using TripWise.Application.Common.Results;

namespace TripWise.Application.Features.Reports;

public static class ReportErrors
{
    public static AppError ForbiddenCompany() =>
        AppError.Forbidden("report.forbidden_company", "Yalnızca kendi firmanızın raporunu görebilirsiniz.");
}
