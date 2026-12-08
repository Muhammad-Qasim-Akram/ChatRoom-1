using Amazon.Runtime;

namespace ChatRoom.Api.Storage;

public static class StorageErrorLog
{
    public static void Log(
        ILogger logger,
        string bucketName,
        string operation,
        Exception exception,
        LogLevel level = LogLevel.Error)
    {
        if (exception is AmazonServiceException serviceException)
        {
            var errorCode = string.IsNullOrWhiteSpace(serviceException.ErrorCode)
                ? "unknown"
                : serviceException.ErrorCode;
            var httpStatus = (int)serviceException.StatusCode;
            var requestId = string.IsNullOrWhiteSpace(serviceException.RequestId)
                ? "unavailable"
                : serviceException.RequestId;

            if (string.Equals(errorCode, "AccessDenied", StringComparison.OrdinalIgnoreCase) ||
                httpStatus == 403)
            {
                logger.Log(
                    level,
                    "storage access denied for bucket {BucketName}: check token scope and permissions. " +
                    "Operation {Operation}, S3 error code {S3ErrorCode}, HTTP status {HttpStatus}, request id {RequestId}",
                    bucketName,
                    operation,
                    errorCode,
                    httpStatus,
                    requestId);
                return;
            }

            logger.Log(
                level,
                "S3 request failed for bucket {BucketName}. Operation {Operation}, S3 error code {S3ErrorCode}, " +
                "HTTP status {HttpStatus}, request id {RequestId}",
                bucketName,
                operation,
                errorCode,
                httpStatus,
                requestId);
            return;
        }

        logger.Log(
            level,
            "Storage operation {Operation} failed for bucket {BucketName} ({ExceptionType})",
            operation,
            bucketName,
            exception.GetType().Name);
    }
}
