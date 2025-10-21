using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;
using HelperSharp;
using Newtonsoft.Json.Linq;
using RestSharp;
using SalesforceSharp.Models;
using SalesforceSharp.Security;
using SalesforceSharp.Serialization;
using RestSharp.Extensions;
using System.Threading.Tasks;
using System.Web;

namespace SalesforceSharp;

/// <summary>
/// The central point to communicate with Salesforce REST API.
/// </summary>
public partial class SalesforceClient
{
    #region Fields
    private string m_accessToken;
    private readonly DynamicJsonDeserializer m_deserializer;
    private readonly RestClient m_restClient;
    private readonly GenericJsonDeserializer genericJsonDeserializer;
    private readonly GenericJsonSerializer updateJsonSerializer;
    private static readonly Regex apiUsageRegexp = MyRegex();
    #endregion

    #region Constructors
    /// <summary>
    /// Initializes a new instance of the <see cref="SalesforceClient"/> class.
    /// </summary>
    public SalesforceClient()
        : this(new RestClient())
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="SalesforceClient"/> class.
    /// </summary>
    /// <param name="restClient">The rest client.</param>
    protected internal SalesforceClient(RestClient restClient)
    {
        m_restClient = restClient;
        ApiVersion = "v61.0";
        m_deserializer = new DynamicJsonDeserializer();
        genericJsonDeserializer = new GenericJsonDeserializer(new SalesforceContractResolver(false));
        updateJsonSerializer = new GenericJsonSerializer(new SalesforceContractResolver(true));
    }
    #endregion

    #region Properties
    /// <summary>
    /// Gets or sets the API version.
    /// </summary>
    /// <remarks>
    /// The default value is v28.0.
    /// </remarks>
    /// <value>
    /// The API version.
    /// </value>
    public string ApiVersion { get; set; }

    /// <summary>
    /// Gets a value indicating whether this instance is authenticated.
    /// </summary>
    /// <value>
    /// <c>true</c> if this instance is authenticated; otherwise, <c>false</c>.
    /// </value>
    public bool IsAuthenticated { get; private set; }

    /// <summary>
    /// Gets the instance URL.
    /// </summary>
    /// <value>
    /// The instance URL.
    /// </value>
    public string InstanceUrl { get; private set; }
    
    /// <summary>
    /// Get current API calls number
    /// </summary>
    /// <value>
    /// current API calls number
    /// </value>        
    public int ApiCallsUsed { get; private set; }
    
    /// <summary>
    /// Get total API calls limit
    /// </summary>
    /// <value>
    /// API calls limit
    /// </value>        
    public int ApiCallsLimit { get; private set; }
    #endregion

    #region Methods
    /// <summary>
    /// Authenticates the client.
    /// </summary>
    /// <param name="authenticationFlow">The authentication flow which will be used to authenticate on REST API.</param>
    public void Authenticate(IAuthenticationFlow authenticationFlow)
    {
        var info = authenticationFlow.Authenticate();
        m_accessToken = info.AccessToken;
        InstanceUrl = info.InstanceUrl;
        IsAuthenticated = true;
    }

    /// <summary>
    /// Executes a SOQL query and returns the result.
    /// </summary>
    /// <param name="query">The SOQL query.</param>
    /// <param name="altUrl">The url to use without the instance url</param>
    /// <returns>The API result for the query.</returns>
    public IList<T> Query<T>(string query, string altUrl = "") where T : new()
    {
        return QueryActionBatch<T>(query, s => { }, altUrl);
    }


    /// <summary>
    /// Executes a SOQL query and returns the result.
    /// </summary>
    /// <param name="query">The SOQL query.</param>
    /// <param name="action">Action to call after getting a non error response.</param>
    /// <param name="altUrl">The url to use without the instance url</param>
    /// <returns>The API result for the query.</returns>
    public IList<T> QueryActionBatch<T>(string query, Action<IList<T>> action, string altUrl = "") where T : new()
    {
        ArgumentNullException.ThrowIfNull(action);

        ExceptionHelper.ThrowIfNullOrEmpty("query", query);

        var escapedQuery = HttpUtility.UrlEncode(query);

        var url = "{0}?q={1}".With(string.IsNullOrEmpty(altUrl) ? GetUrl("query") : GetAltUrl(altUrl), escapedQuery);

        var returns = new List<T>();
        RestResponse<SalesforceQueryResult<T>> response = null;

        do
        {
            if (response != null)
            {
                url = GetNextRecordsUrl(response);
            }

            if (string.IsNullOrEmpty(url))
            {
                break;
            }

            response = Request<SalesforceQueryResult<T>>(url);
            if (response == null || response.Data == null) continue;

            if (response.Data.Records.Count == 0) continue;
            try
            {
                var customResponse = genericJsonDeserializer.Deserialize<SalesforceQueryResult<T>>(response);
                if (customResponse == null) continue;
                action(customResponse.Records);
                returns.AddRange(customResponse.Records);
            }
            catch (Exception)
            {
                throw;
            }


        } while (response != null && response.Data != null && !response.Data.Done && !string.IsNullOrEmpty(response.Data.NextRecordsUrl));

        return returns;
    }


    private string GetNextRecordsUrl<T>(RestResponse<SalesforceQueryResult<T>> previousResponse) where T : new()
    {
        if (previousResponse == null || previousResponse.Data == null ||
            string.IsNullOrEmpty(previousResponse.Data.NextRecordsUrl))
        {
            return string.Empty;
        }
        return InstanceUrl + previousResponse.Data.NextRecordsUrl;

    }

    /// <summary>
    /// Finds a record by Id.
    /// </summary>
    /// <typeparam name="T">The record type.</typeparam>
    /// <param name="objectName">The name of the object in Salesforce.</param>
    /// <param name="recordId">The record id.</param>
    /// <param name="altUrl">The url to use without the instance url</param>
    /// <returns>The record with the specified id.</returns>
    public T FindById<T>(string objectName, string recordId, string altUrl) where T : new()
    {
        ExceptionHelper.ThrowIfNullOrEmpty("objectName", objectName);
        ExceptionHelper.ThrowIfNullOrEmpty("recordId", recordId);
        ExceptionHelper.ThrowIfNullOrEmpty("altUrl", altUrl);

        var result = Query<T>("SELECT {0} FROM {1} WHERE Id = '{2}'".With(GetRecordProjection(typeof(T)), objectName, recordId), altUrl);

        return result.FirstOrDefault();
    }

    /// <summary>
    /// Finds a record by Id.
    /// </summary>
    /// <typeparam name="T">The record type.</typeparam>
    /// <param name="objectName">The name of the object in Salesforce.</param>
    /// <param name="recordId">The record id.</param>
    /// <returns>The record with the specified id.</returns>
    public T FindById<T>(string objectName, string recordId) where T : new()
    {
        ExceptionHelper.ThrowIfNullOrEmpty("objectName", objectName);
        ExceptionHelper.ThrowIfNullOrEmpty("recordId", recordId);

        var result = Query<T>("SELECT {0} FROM {1} WHERE Id = '{2}'".With(GetRecordProjection(typeof(T)), objectName, recordId));

        return result.FirstOrDefault();
    }

    /// <summary>
    /// Obtains a JSON representation of fields an meta data for a given object type
    /// </summary>
    /// <param name="objectName">The name of the object in Salesforce.</param>
    /// <returns></returns>
    public string ReadMetaData(string objectName)
    {
        ExceptionHelper.ThrowIfNullOrEmpty("objectName", objectName);

        var response = Request<object>(GetUrl("sobjects"), string.Format("{0}/describe/", objectName));

        return response.Content;
    }

    /// <summary>
    /// Creates a record
    /// </summary>
    /// <param name="objectName">The name of the object in Salesforce.</param>
    /// <param name="record">The record to be created.</param>
    /// <param name="altUrl">The url to use without the instance url</param>
    /// <returns>The Id of created record.</returns>
    public string Create(string objectName, object record, string altUrl)
    {
        DynamicJsonDeserializer dynamicJsonDeserializer = new();
        ExceptionHelper.ThrowIfNullOrEmpty("objectName", objectName);
        ExceptionHelper.ThrowIfNull("record", record);
        ExceptionHelper.ThrowIfNullOrEmpty("altUrl", altUrl);

        var response = Request<object>(GetAltUrl(altUrl), objectName, record, Method.Post);
        return dynamicJsonDeserializer.Deserialize<dynamic>(response).id.Value;
    }

    /// <summary>
    /// Creates a record.
    /// </summary>
    /// <param name="objectName">The name of the object in Salesforce.</param>
    /// <param name="record">The record to be created.</param>
    /// <returns>The Id of created record.</returns>
    public string Create(string objectName, object record)
    {
        DynamicJsonDeserializer dynamicJsonDeserializer = new();
        ExceptionHelper.ThrowIfNullOrEmpty("objectName", objectName);
        ExceptionHelper.ThrowIfNull("record", record);

        var response = Request<object>(GetUrl("sobjects"), objectName, record, Method.Post);
        return dynamicJsonDeserializer.Deserialize<dynamic>(response).id.Value;
    }

    /// <summary>
    /// Updates a record.
    /// </summary>
    /// <param name="objectName">The name of the object in Salesforce.</param>
    /// <param name="recordId">The record id.</param>
    /// <param name="record">The record to be updated.</param>
    public async Task<bool> Update(string objectName, string recordId, object record)
    {
        ExceptionHelper.ThrowIfNullOrEmpty("objectName", objectName);
        ExceptionHelper.ThrowIfNullOrEmpty("recordId", recordId);
        ExceptionHelper.ThrowIfNull("record", record);

        var response = await RequestRaw(GetUrl("sobjects"), "{0}/{1}".With(objectName, recordId), record, Method.Patch);

        // HTTP status code 204 is returned if an existing record is updated.
        var recordUpdated = response.StatusCode == HttpStatusCode.NoContent;

        return recordUpdated;
    }

    /// <summary>
    /// Updates a record.
    /// </summary>
    /// <param name="objectName">The name of the object in Salesforce.</param>
    /// <param name="recordId">The record id.</param>
    /// <param name="record">The record to be updated.</param>
    /// <param name="altUrl">The url to use without the instance url</param>
    public async Task<bool> Update(string objectName, string recordId, object record, string altUrl)
    {
        ExceptionHelper.ThrowIfNullOrEmpty("objectName", objectName);
        ExceptionHelper.ThrowIfNullOrEmpty("recordId", recordId);
        ExceptionHelper.ThrowIfNull("record", record);
        ExceptionHelper.ThrowIfNullOrEmpty("altUrl", altUrl);

        var response = await RequestRaw(GetAltUrl(altUrl), "{0}/{1}".With(objectName, recordId), record, Method.Patch);

        // HTTP status code 204 is returned if an existing record is updated.
        var recordUpdated = response.StatusCode == HttpStatusCode.NoContent;

        return recordUpdated;
    }

    /// <summary>
    /// Deletes a record.
    /// </summary>
    /// <param name="objectName">The name of the object in Salesforce.</param>
    /// <param name="recordId">The record id which will be deleted.</param>
    /// <param name="altUrl">The url to use without the instance url</param>
    /// <returns>True if was deleted, otherwise false.</returns>
    public bool Delete(string objectName, string recordId, string altUrl)
    {
        ExceptionHelper.ThrowIfNullOrEmpty("objectName", objectName);
        ExceptionHelper.ThrowIfNullOrEmpty("recordId", recordId);
        ExceptionHelper.ThrowIfNullOrEmpty("altUrl", altUrl);

        var response = Request<object>(GetAltUrl(altUrl), "{0}/{1}".With(objectName, recordId), null, Method.Delete);

        // HTTP status code 204 is returned if an existing record is deleted.
        var recoredDeleted = response.StatusCode == HttpStatusCode.NoContent;

        return recoredDeleted;
    }

    /// <summary>
    /// Deletes a record.
    /// </summary>
    /// <param name="objectName">The name of the object in Salesforce.</param>
    /// <param name="recordId">The record id which will be deleted.</param>
    /// <returns>True if was deleted, otherwise false.</returns>
    public bool Delete(string objectName, string recordId)
    {
        ExceptionHelper.ThrowIfNullOrEmpty("objectName", objectName);
        ExceptionHelper.ThrowIfNullOrEmpty("recordId", recordId);

        var response = Request<object>(GetUrl("sobjects"), "{0}/{1}".With(objectName, recordId), null, Method.Delete);

        // HTTP status code 204 is returned if an existing record is deleted.
        var recoredDeleted = response.StatusCode == HttpStatusCode.NoContent;

        return recoredDeleted;
    }

    /// <summary>
    /// Get sObject Details.
    /// </summary>
    /// <param name="sobjectApiName">object Api Id</param>
    /// <param name="altUrl">The url to use without the instance url</param>
    /// <returns></returns>
    public SalesforceObject GetSObjectDetail(string sobjectApiName, string altUrl = "")
    {
        var url = "{0}/{1}/describe".With(string.IsNullOrEmpty(altUrl) ? GetUrl("sobjects") : GetAltUrl(altUrl), sobjectApiName);

        var response = Request<SalesforceObject>(url);
        return response.Data;
    }

    /// <summary>
    /// Returns the raw content of a GET request to the given object
    /// </summary>
    /// <param name="objectName">The object name</param>
    /// <param name="recordId">The record id</param>
    /// <param name="altUrl">The url to use without the instance url</param>
    /// <returns>The returned content as a string</returns>
    public async Task<string> GetRawContent(string objectName, string recordId, string altUrl)
    {
        ExceptionHelper.ThrowIfNullOrEmpty("objectName", objectName);
        ExceptionHelper.ThrowIfNullOrEmpty("recordId", recordId);
        ExceptionHelper.ThrowIfNullOrEmpty("altUrl", altUrl);

        var response = await RequestRaw(GetAltUrl(altUrl), "{0}/{1}".With(objectName, recordId));

        return response.Content;
    }

    /// <summary>
    /// Returns the raw content of a GET request to the given object
    /// </summary>
    /// <param name="objectName">The object name</param>
    /// <param name="recordId">The record id</param>
    /// <returns>The returned content as a string</returns>
    public async Task<string> GetRawContent(string objectName, string recordId)
    {
        ExceptionHelper.ThrowIfNullOrEmpty("objectName", objectName);
        ExceptionHelper.ThrowIfNullOrEmpty("recordId", recordId);

        var response = await RequestRaw(GetUrl("sobjects"), "{0}/{1}".With(objectName, recordId));

        return response.Content;
    }

    /// <summary>
    /// Returns the raw byte array of a GET request to the given object
    /// </summary>
    /// <param name="objectName">The object name</param>
    /// <param name="recordId">The record id</param>
    /// <param name="altUrl">The url to use without the instance url</param>
    /// <returns>The returned binary content as a byte array</returns>
    public async Task<byte[]> GetRawBytes(string objectName, string recordId, string altUrl)
    {
        ExceptionHelper.ThrowIfNullOrEmpty("objectName", objectName);
        ExceptionHelper.ThrowIfNullOrEmpty("recordId", recordId);
        ExceptionHelper.ThrowIfNullOrEmpty("altUrl", altUrl);

        var response = await RequestRaw(GetAltUrl(altUrl), "{0}/{1}".With(objectName, recordId));

        return response.RawBytes;
    }

    /// <summary>
    /// Returns the raw byte array of a GET request to the given object
    /// </summary>
    /// <param name="objectName">The object name</param>
    /// <param name="recordId">The record id</param>
    /// <returns>The returned binary content as a byte array</returns>
    public async Task<byte[]> GetRawBytes(string objectName, string recordId)
    {
        ExceptionHelper.ThrowIfNullOrEmpty("objectName", objectName);
        ExceptionHelper.ThrowIfNullOrEmpty("recordId", recordId);

        var response = await RequestRaw(GetUrl("sobjects"), "{0}/{1}".With(objectName, recordId));

        return response.RawBytes;
    }

    #endregion

    #region Requests
    /// <summary>
    /// Perform the request against Salesforce's REST API.
    /// </summary>
    /// <typeparam name="T">The return type.</typeparam>
    /// <param name="baseUrl">The base URL.</param>
    /// <param name="objectName">The Name of the object.</param>
    /// <param name="record">The record.</param>
    /// <param name="method">The http method.</param>
    /// <exception cref="System.InvalidOperationException">Please, execute Authenticate method before call any REST API operation.</exception>
    protected RestResponse<T> Request<T>(string baseUrl, string objectName = null, object record = null, Method method = Method.Get) where T : new()
    {
        if (!IsAuthenticated)
        {
            throw new InvalidOperationException("Please, execute Authenticate method before call any REST API operation.");
        }

        var request = BuildRequest(baseUrl, objectName, record, method);

        var response = m_restClient.Execute<T>(request);
        CheckApiException(response);

        return response;
    }

    /// <summary>
    /// Perform the request against Salesforce's REST API.
    /// </summary>
    /// <param name="baseUrl">The base URL.</param>
    /// <param name="objectName">The Name of the object.</param>
    /// <param name="record">The record.</param>
    /// <param name="method">The http method.</param>
    /// <exception cref="System.InvalidOperationException">Please, execute Authenticate method before call any REST API operation.</exception>
    protected async Task<RestResponse> RequestRaw(string baseUrl, string objectName = null, object record = null, Method method = Method.Get)
    {
        if (!IsAuthenticated)
        {
            throw new InvalidOperationException("Please, execute Authenticate method before call any REST API operation.");
        }

        var request = BuildRequest(baseUrl, objectName, record, method);

        RestResponse response = await m_restClient.ExecuteAsync(request);
        CheckApiException(response);
        ExtractLimitsInfo(response);

        return response;
    }

    /// <summary>
    /// Builds a rest request
    /// </summary>
    /// <param name="baseUrl">The base URL.</param>
    /// <param name="objectName">The Name of the object.</param>
    /// <param name="record">The record.</param>
    /// <param name="method">The http method.</param>
    /// <returns>A rest request object</returns>
    private RestRequest BuildRequest(string baseUrl, string objectName, object record, Method method)
    {
        Uri uri = new(baseUrl);
        var client = new RestClient(uri);
        //m_restClient.BaseUrl = uri;
        var request = new RestRequest(objectName)
        {
            RequestFormat = DataFormat.Json,
            Method = method
        };
        request.AddHeader("Authorization", "Bearer " + m_accessToken);

        if (record != null)
        {
            request.AddParameter("application/json; charset=utf-8", updateJsonSerializer.Serialize(record), ParameterType.RequestBody);
        }
        return request;
    }

    /// <summary>
    /// Checks if an API exception was throw in the response.
    /// </summary>
    /// <param name="response">The response.</param>
    /// <exception cref="SalesforceException">
    /// </exception>
    private void CheckApiException(RestResponse response)
    {
        DynamicJsonDeserializer dynamicJsonDeserializer = new();

        if ((int)response.StatusCode > 299)
        {
            var responseData = dynamicJsonDeserializer.Deserialize<dynamic>(response);

            var error = responseData[0];

            if (error.fields is not JArray fieldsArray)
            {
                throw new SalesforceException(error.errorCode.Value, error.message.Value);
            }
            else
            {
                throw new SalesforceException(error.errorCode.Value, error.message.Value, fieldsArray.Select(v => (string)v).ToArray());
            }
        }

        if (response.ErrorException != null)
        {
            var ex = new FormatException(string.Format("{0}{1}{2}", response.ErrorException.Message, Environment.NewLine, response.Content));
            throw ex;
        }
    }
    
    private void ExtractLimitsInfo(RestResponse response)
    {
        var limitHeader = response.Headers?.FirstOrDefault(h => h.Name == "Sforce-Limit-Info");
        if (limitHeader?.Value != null)
        {
            var match = apiUsageRegexp.Match(limitHeader.Value.ToString());
            if (match.Success)
            {
                ApiCallsUsed = int.Parse(match.Groups[1].Value);
                ApiCallsLimit = int.Parse(match.Groups[2].Value);
            }
        }
    }
    #endregion

    #region Helpers
    /// <summary>
    /// Gets the record projection fields.
    /// </summary>
    /// <param name="recordType">Type of the record.</param>
    /// <returns></returns>
    public static string GetRecordProjection(Type recordType)
    {
        var propNames = new List<string>();

        var props = recordType.GetProperties();
        foreach (var prop in props)
        {
            var sfAttrs = prop.GetCustomAttributes(typeof (SalesforceAttribute), true);
            // If Ignore then we shouldn't include it.
            if (sfAttrs.Length != 0)
            {
                if (sfAttrs.FirstOrDefault() is SalesforceAttribute sfAttr)
                {
                    if (sfAttr.Ignore)
                    {
                        continue;
                    }
                    if (!string.IsNullOrEmpty(sfAttr.FieldName))
                    {
                        propNames.Add(sfAttr.FieldName);
                        continue;
                    }
                }
            }

            propNames.Add(prop.Name);
        }

        return string.Join(", ", propNames);
    }

    /// <summary>
    /// Gets the URL.
    /// </summary>
    /// <param name="resourceName">Name of the resource.</param>
    /// <returns></returns>
    protected string GetUrl(string resourceName)
    {
        return "{0}/services/data/{1}/{2}".With(InstanceUrl, ApiVersion, resourceName);
    }

    /// <summary>
    /// Gets URL of use with custom restful endpoint.
    /// </summary>
    /// <param name="url">URL of alternate service</param>
    /// <returns></returns>
    protected string GetAltUrl(string url)
    {
        return "{0}/{1}".With(InstanceUrl, url);
    }

    [GeneratedRegex(@"api-usage=(\d+)/(\d+)", RegexOptions.Compiled)]
    private static partial Regex MyRegex();
    #endregion
}
