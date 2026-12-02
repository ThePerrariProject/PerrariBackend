using FluentValidation;
using Perrari.Application.DTOs.Auth;
using Perrari.Application.Validators.Users;

namespace Perrari.Application.Validators.Auth;

public class ForgotPasswordDtoValidator : AbstractValidator<ForgotPasswordDto>
{
    public ForgotPasswordDtoValidator()
    {
        RuleFor(x => x.Email).Cascade(CascadeMode.Stop)
            .NotEmpty().WithMessage("Ingrese su correo.")
            .MaximumLength(255).WithMessage("El correo no puede superar los 255 caracteres.")
            .EmailAddress().WithMessage("Ingrese un correo válido.");
    }
}

public class ResetPasswordDtoValidator : AbstractValidator<ResetPasswordDto>
{
    public ResetPasswordDtoValidator()
    {
        RuleFor(x => x.Token).NotEmpty().WithMessage(AuthMessages.Required).MaximumLength(200);
        RuleFor(x => x.NewPassword).Cascade(CascadeMode.Stop).MustBeStrongPassword();
    }
}
