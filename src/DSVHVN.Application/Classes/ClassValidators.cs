using DSVHVN.Application.Common;
using DSVHVN.Domain.Classes;
using DSVHVN.Domain.Rules;
using FluentValidation;

namespace DSVHVN.Application.Classes;

public sealed class ClassRequestValidator : AbstractValidator<ClassRequest>
{
    public ClassRequestValidator()
    {
        RuleFor(x => x.Name).RequiredText("tên lớp", "Tên lớp", ClassRules.NameMaxLength);

        var required = Messages.Required("khối lớp");
        var invalid = Messages.Invalid("Khối lớp", $"phải là số nguyên từ {SchoolClass.MinGrade} đến {SchoolClass.MaxGrade}");
        RuleFor(x => x.Grade).Cascade(CascadeMode.Stop)
            .NotNull().WithErrorCode(required.Code).WithMessage(required.Text)
            .InclusiveBetween((int)SchoolClass.MinGrade, (int)SchoolClass.MaxGrade)
            .WithErrorCode(invalid.Code).WithMessage(invalid.Text);

        var yearRequired = Messages.Required("năm học");
        var yearInvalid = Messages.Invalid("Năm học", "phải là mã năm học hợp lệ");
        RuleFor(x => x.SchoolYearId).Cascade(CascadeMode.Stop)
            .NotNull().WithErrorCode(yearRequired.Code).WithMessage(yearRequired.Text)
            .GreaterThan(0).WithErrorCode(yearInvalid.Code).WithMessage(yearInvalid.Text);
    }
}
