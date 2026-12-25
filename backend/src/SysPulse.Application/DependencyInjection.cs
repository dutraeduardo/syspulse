using FluentValidation;
using MediatR;
using Microsoft.Extensions.DependencyInjection;
using SysPulse.Application.Behaviors;

namespace SysPulse.Application;

/// <summary>
/// Service registration helpers for the <c>SysPulse.Application</c> CQRS/MediatR layer.
/// </summary>
public static class DependencyInjection
{
    /// <summary>
    /// Registers MediatR handlers, FluentValidation validators, and audit/validation pipeline behaviors.
    /// </summary>
    public static IServiceCollection AddSysPulseApplication(this IServiceCollection services)
    {
        var assembly = typeof(DependencyInjection).Assembly;
        services.AddMediatR(cfg =>
        {
            cfg.RegisterServicesFromAssembly(assembly);
            cfg.AddBehavior(typeof(IPipelineBehavior<,>), typeof(AuditLoggingBehavior<,>));
            cfg.AddBehavior(typeof(IPipelineBehavior<,>), typeof(ValidationBehavior<,>));
        });
        services.AddValidatorsFromAssembly(assembly);
        return services;
    }
}
