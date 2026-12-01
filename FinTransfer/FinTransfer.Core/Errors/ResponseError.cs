namespace FinTransfer.Core.Errors
{
    public class ResponseError
    {
        public int Code { get; set; }
        public string Key { get; set; }
        public string Message { get; set; }

        public ResponseError(int code, string key, string message)
        {
            Code = code;
            Key = key;
            Message = message;
        }
    }
}