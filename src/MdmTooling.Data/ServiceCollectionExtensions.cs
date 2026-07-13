using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MdmTooling.Data.Repositories;

namespace MdmTooling.Data;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddMdmData(this IServiceCollection services, string connectionString)
    {
        services.AddDbContext<MdmDbContext>(opt =>
            opt.UseSqlServer(connectionString, o => o.UseCompatibilityLevel(120)));
        services.AddScoped<AssemblyRepository>();
        return services;
    }
}
