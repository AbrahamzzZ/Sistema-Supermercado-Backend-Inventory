using Domain.Model.Dto;
using Infrastructure.Repository.InterfacesServices;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Inventory.Controllers
{
    [Authorize]
    [Route("api/[controller]")]
    [ApiController]
    public class ReservaStockController : ControllerBase
    {
        private readonly IReservaStockService _reservaStockService;

        public ReservaStockController(IReservaStockService reservaStockService)
        {
            _reservaStockService = reservaStockService;
        }

        [HttpPost]
        public async Task<IActionResult> Reservar([FromBody] SolicitudReservaStock solicitud)
        {
            var response = await _reservaStockService.ReservarAsync(solicitud);
            return response.IsSuccess ? Ok(response) : BadRequest(response);
        }

        [HttpPost("{idReserva:guid}/liberar")]
        public async Task<IActionResult> Liberar(Guid idReserva)
        {
            var response = await _reservaStockService.LiberarAsync(idReserva);
            return response.IsSuccess ? Ok(response) : BadRequest(response);
        }
    }
}
