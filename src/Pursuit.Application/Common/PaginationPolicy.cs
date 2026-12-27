using Pursuit.Domain.Exceptions;

namespace Pursuit.Application.Common;

public static class PaginationPolicy
{
    public const int DefaultPageSize = 10;
    public const int MaxPageSize = 50;

    public static void EnsureValid(int page, int pageSize)
    {
        if (page < 1)
            throw new InvalidRequestException("Page must be at least 1.");

        if (pageSize < 1 || pageSize > MaxPageSize)
        {
            throw new InvalidRequestException(
                $"Page size must be between 1 and {MaxPageSize}.");
        }

        if ((long)(page - 1) * pageSize > int.MaxValue)
            throw new InvalidRequestException("The requested page is too large.");
    }
}
