using Domain.Model.Dto;
using FluentValidation;
using Infrastructure.Kafka;
using Infrastructure.Repository;
using Infrastructure.Repository.InterfacesRepository;
using Infrastructure.Repository.InterfacesServices;
using Infrastructure.Security;
using Infrastructure.Services;
using Infrastructure.Services.Interface;
using Infrastructure.Services.Validators;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Infrastructure.Extensions
{
    public static class DependencyInjection
    {
        public static IServiceCollection AddRepositories(this IServiceCollection services)
        {
            services.AddScoped<IProductoStockRepository, ProductoStockRepository>();
            services.AddScoped<IReservaStockRepository, ReservaStockRepository>();
            return services;
        }

        public static IServiceCollection AddServices(this IServiceCollection services)
        {
            services.AddScoped<ICurrentUserService, CurrentUserService>();
            services.AddScoped<IMasterData, MasterDataValidationService>();
            services.AddScoped<IProductoStockService, ProductoMovimientoStockService>();
            services.AddScoped<IProductoStockConsultaService, ProductoStockConsultaService>();
            services.AddScoped<IReservaStockService, ReservaStockService>();
            services.AddScoped<MovimientoStockProcessor>();
            return services;
        }

        public static IServiceCollection AddValidators(this IServiceCollection services)
        {
            services.AddScoped<IValidator<ProductoMovimientoStock>, ProductoStockValidator>();
            return services;
        }

        public static IServiceCollection AddKafkaConsumers(this IServiceCollection services, IConfiguration configuration)
        {
            if (configuration.GetValue("Kafka:Enabled", true))
            {
                services.AddSingleton<IDlqPublisher, KafkaDlqPublisher>();
                services.AddHostedService<MovimientoStockConsumer>();
            }
            return services;
        }

        public static IServiceCollection AddReservasStock(this IServiceCollection services, IConfiguration configuration)
        {
            if (configuration.GetValue("Reservas:LiberacionAutomatica", true))
                services.AddHostedService<LiberadorReservasVencidas>();
            return services;
        }
    }
}
