using Microsoft.AspNetCore.Mvc;
using MonitoraUFF_API.Application;
using MonitoraUFF_API.Application.DTOs;
using MonitoraUFF_API.Core.Interfaces;

namespace MonitoraUFF_API.Controllers;

[ApiController]
[Route("api/cameras")]
public class CamerasController : ControllerBase
{
    private readonly ICameraRepository _cameraRepository;
    private readonly IMediaLinkService _links;

    public CamerasController(ICameraRepository cameraRepository, IMediaLinkService links)
    {
        _cameraRepository = cameraRepository;
        _links = links;
    }

    /// <summary>Câmeras de todas as instâncias (RF03) ou de uma instância (RF04).</summary>
    [HttpGet("all")]
    public async Task<ActionResult<IEnumerable<CameraDto>>> GetAll([FromQuery] int? instanceId)
    {
        var cameras = await _cameraRepository.GetActiveAsync(instanceId);
        return Ok(cameras.Select(c => c.ToDto(_links)));
    }

    [HttpGet("{id:int}")]
    public async Task<ActionResult<CameraDto>> GetById(int id)
    {
        var camera = await _cameraRepository.GetByIdAsync(id);
        return camera is null || !camera.IsActive ? NotFound() : Ok(camera.ToDto(_links));
    }
}
