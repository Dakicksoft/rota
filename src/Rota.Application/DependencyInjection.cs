// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Reflection;
using Rota.Application.Common.Contracts;
using Rota.Application.Pipeline;
using Microsoft.Extensions.DependencyInjection;

namespace Rota.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddValidatorsFromAssembly(Assembly.GetExecutingAssembly());
        services.AddScoped(typeof(IPipelineBehavior<,>), typeof(FusionCacheBehaviour<,>));
        services.AddScoped(typeof(IPipelineBehavior<,>), typeof(FusionCacheRefreshBehaviour<,>));
        services.AddScoped(typeof(IPipelineBehavior<,>), typeof(MessageValidatorBehaviour<,>));
        services.AddScoped<Features.LoadPlans.LoadingCompletionTracker>();
        services.AddScoped(typeof(IPipelineBehavior<,>), typeof(Features.LoadPlans.LoadingCompletionBehaviour<,>));
        services.AddMediator(options=>
        {
            options.ServiceLifetime = ServiceLifetime.Scoped;
        });

        return services;
    }
}

