using FinTransfer.Core.Results;
using Microsoft.AspNetCore.Mvc;

namespace FinTransfer.WebAPI.Controllers.Base;

[ApiController]
public abstract class BaseApiController : ControllerBase
{
    protected IActionResult HandleResult(Result result)
    {
        if (result.IsSuccess)
        {
            return Ok(result);
        }

        return StatusCode(result.Error!.StatusCode, result);
    }

    protected IActionResult HandleResult<T>(Result<T> result)
    {
        if (result.IsSuccess)
        {
            return Ok(result);
        }

        return StatusCode(result.Error!.StatusCode, result);
    }
}