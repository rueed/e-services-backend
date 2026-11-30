namespace TimeSheetSystem.Exceptions
{
    public class BusinessException :Exception
    {
        public BusinessException(string message) :base(message)//base is a keyword that calls the parent constructor 
        {

        }
    }
}
