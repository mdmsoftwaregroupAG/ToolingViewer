using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MdmTooling.Data.Repositories;

namespace MdmTooling.Data;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddMdmData(this IServiceCollection services, string connectionString)
    {
        services.AddDbContext<MdmDbContext>(opt => opt.UseSqlServer(connectionString));
        services.AddScoped<AssemblyRepository>();
        return services;
    }
}
