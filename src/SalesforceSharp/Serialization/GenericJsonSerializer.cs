using Newtonsoft.Json;
using RestSharp;
using RestSharp.Serializers;

namespace SalesforceSharp.Serialization
{
    internal class GenericJsonSerializer(SalesforceContractResolver salesForceContractResolver) : ISerializer
    {
        private readonly SalesforceContractResolver salesForceContractResolver = salesForceContractResolver;

        public string Serialize(object obj)
        {
            return JsonConvert.SerializeObject(obj, Formatting.Indented, new JsonSerializerSettings(){ContractResolver = salesForceContractResolver});
        }

        public string RootElement { get; set; }
        public string Namespace { get; set; }
        public string DateFormat { get; set; }
        public string ContentType { get; set; }
        ContentType ISerializer.ContentType { get => throw new System.NotImplementedException(); set => throw new System.NotImplementedException(); }
    }
}