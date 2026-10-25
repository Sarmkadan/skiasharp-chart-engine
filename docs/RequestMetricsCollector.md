# RequestMetricsCollector

The `RequestMetricsCollector` class provides an in-memory mechanism for recording and aggregating request-level metrics for endpoints within the `skiasharp-chart-engine`. For each request it stores the endpoint, HTTP status code, elapsed time, and payload sizes, and it can summarize them per endpoint, across all endpoints, or within a recent time window. It lives in the `SkiaSharpChartEngine.Diagnostics` namespace.

## API

### Constructors

*   **`RequestMetricsCollector()`**
    Initializes a new, empty instance of the `RequestMetricsCollector` class.

### Methods

*   **`void RecordRequest(string endpoint, int statusCode, long elapsedMilliseconds, int requestSize = 0, int responseSize = 0)`**
    Records metrics for a single request.
    *   `endpoint`: The identifier of the endpoint that handled the request. If `null` or empty, the call is ignored.
    *   `statusCode`: The HTTP status code of the response. Codes in the range 200–299 are counted as successful; all others are counted as errors.
    *   `elapsedMilliseconds`: The time taken to process the request, in milliseconds.
    *   `requestSize`: The size of the request payload, in bytes. Defaults to `0`.
    *   `responseSize`: The size of the response payload, in bytes. Defaults to `0`.
    *   Each endpoint keeps at most 10,000 recent metrics; when the limit is exceeded, the oldest entries are discarded.

*   **`EndpointMetrics? GetEndpointMetrics(string endpoint)`**
    Retrieves aggregated metrics for the specified endpoint across all recorded requests.
    *   `endpoint`: The identifier of the endpoint to query.
    *   **Returns**: An `EndpointMetrics` object if data exists for the endpoint; otherwise, `null`.
    *   **Throws**: `ArgumentNullException` if `endpoint` is `null`; `ArgumentException` if it is empty.

*   **`List<EndpointMetrics> GetAllEndpointMetrics()`**
    Retrieves aggregated metrics for every endpoint that has recorded data.
    *   **Returns**: A `List<EndpointMetrics>` sorted by `RequestCount` in descending order. The list is empty if nothing has been recorded.

*   **`SystemMetrics GetSystemMetrics()`**
    Retrieves a summary across all tracked endpoints.
    *   **Returns**: A `SystemMetrics` object. If nothing has been recorded, all of its values are zero.

*   **`EndpointMetrics? GetEndpointMetricsForPeriod(string endpoint, TimeSpan period)`**
    Retrieves metrics for the specified endpoint limited to requests recorded within the last `period` (measured back from the current UTC time).
    *   `endpoint`: The identifier of the endpoint to query.
    *   `period`: The length of the time window, counted backwards from now.
    *   **Returns**: An `EndpointMetrics` object if at least one request falls inside the window; otherwise, `null`.
    *   **Throws**: `ArgumentNullException` if `endpoint` is `null`; `ArgumentException` if it is empty.

*   **`void Clear()`**
    Removes all recorded metrics for all endpoints.

## Result Types

### EndpointMetrics

Returned by `GetEndpointMetrics`, `GetAllEndpointMetrics`, and `GetEndpointMetricsForPeriod`.

| Property | Description |
| :--- | :--- |
| `string Endpoint` | The identifier of the endpoint. |
| `int RequestCount` | The number of requests included in the result. |
| `int SuccessCount` | The number of requests with a 2xx status code. |
| `int ErrorCount` | The number of requests with a status code outside 2xx. |
| `double SuccessRate` | The percentage of successful requests, from 0 to 100. |
| `long AverageResponseTimeMs` | The average elapsed time in milliseconds (truncated to a whole number). |
| `long MinResponseTimeMs` | The smallest elapsed time in milliseconds. |
| `long MaxResponseTimeMs` | The largest elapsed time in milliseconds. |
| `long MedianResponseTimeMs` | The median elapsed time in milliseconds. Set by `GetEndpointMetrics` only. |
| `long P95ResponseTimeMs` | The 95th percentile elapsed time in milliseconds. Set by `GetEndpointMetrics` only. |
| `long P99ResponseTimeMs` | The 99th percentile elapsed time in milliseconds. Set by `GetEndpointMetrics` only. |
| `long AverageRequestSize` | The average request payload size in bytes. Set by `GetEndpointMetrics` only. |
| `long AverageResponseSize` | The average response payload size in bytes. Set by `GetEndpointMetrics` only. |
| `Dictionary<int, int> StatusCodeDistribution` | The number of requests for each HTTP status code. |
| `DateTime FirstSeenAt` | The UTC timestamp of the earliest request in the result. |
| `DateTime LastSeenAt` | The UTC timestamp of the latest request in the result. |

### SystemMetrics

Returned by `GetSystemMetrics`.

| Property | Description |
| :--- | :--- |
| `long TotalRequests` | The total number of requests across all endpoints. |
| `long TotalSuccessful` | The total number of 2xx requests across all endpoints. |
| `long TotalErrors` | The total number of non-2xx requests across all endpoints. |
| `double OverallSuccessRate` | The percentage of successful requests across all endpoints, from 0 to 100. |
| `long AverageResponseTimeMs` | The unweighted mean of the per-endpoint average response times, in milliseconds. |
| `long MinResponseTimeMs` | The lowest per-endpoint average response time, in milliseconds. |
| `long MaxResponseTimeMs` | The highest per-endpoint average response time, in milliseconds. |
| `int MonitoredEndpoints` | The number of endpoints with recorded data. |
| `TimeSpan SamplePeriod` | The span from the earliest to the latest recorded request across all endpoints. |

### RequestMetric

An individual request record stored by the collector. It is not returned by any collector method, but it is the unit the aggregates are computed from.

| Property | Description |
| :--- | :--- |
| `string Endpoint` | The identifier of the endpoint that handled the request. |
| `int StatusCode` | The HTTP status code of the response. |
| `long ElapsedMilliseconds` | The time taken to process the request, in milliseconds. |
| `int RequestSize` | The request payload size, in bytes. |
| `int ResponseSize` | The response payload size, in bytes. |
| `DateTime Timestamp` | The UTC time the request was recorded. |
| `bool IsSuccess` | `true` if the status code is in the 200–299 range. |

## Usage

### Example 1: Recording Request Metrics

```csharp
var collector = new RequestMetricsCollector();

// Record a successful request
collector.RecordRequest("api/chart/render", statusCode: 200, elapsedMilliseconds: 150, requestSize: 512, responseSize: 2048);

// Record a failed request (sizes default to 0)
collector.RecordRequest("api/chart/render", statusCode: 500, elapsedMilliseconds: 50);

// Requests with a null or empty endpoint are ignored
collector.RecordRequest(string.Empty, statusCode: 200, elapsedMilliseconds: 10);
```

### Example 2: Analyzing a Single Endpoint

```csharp
var collector = new RequestMetricsCollector();
// ... assume requests are recorded over time ...

var metrics = collector.GetEndpointMetrics("api/chart/render");
if (metrics != null)
{
    Console.WriteLine($"Requests: {metrics.RequestCount}, success rate: {metrics.SuccessRate:F1}%");
    Console.WriteLine($"P95 latency: {metrics.P95ResponseTimeMs}ms");
    Console.WriteLine($"Average response size: {metrics.AverageResponseSize} bytes");
}
else
{
    Console.WriteLine("No metrics found for the specified endpoint.");
}
```

### Example 3: Ranking Endpoints and System Overview

```csharp
var collector = new RequestMetricsCollector();
// ... assume requests are recorded over time ...

// Busiest endpoints first
foreach (var endpoint in collector.GetAllEndpointMetrics())
{
    Console.WriteLine(endpoint); // EndpointMetrics.ToString() summary line
}

var system = collector.GetSystemMetrics();
Console.WriteLine($"Total requests: {system.TotalRequests}");
Console.WriteLine($"Overall success rate: {system.OverallSuccessRate:F1}%");
Console.WriteLine($"Monitored endpoints: {system.MonitoredEndpoints}");
```

### Example 4: Looking at a Recent Time Window

```csharp
var collector = new RequestMetricsCollector();
// ... assume requests are recorded over time ...

// Only requests from the last 5 minutes
var recent = collector.GetEndpointMetricsForPeriod("api/chart/render", TimeSpan.FromMinutes(5));
if (recent != null)
{
    Console.WriteLine($"Last 5 minutes: {recent.RequestCount} requests, average {recent.AverageResponseTimeMs}ms");
}
```

### Example 5: Resetting Collected Data

```csharp
var collector = new RequestMetricsCollector();
collector.RecordRequest("api/chart/render", statusCode: 200, elapsedMilliseconds: 80);

collector.Clear();

Console.WriteLine(collector.GetSystemMetrics().TotalRequests); // 0
```

## Notes

*   **Thread Safety**: Recording and reading are designed for concurrent use. Each endpoint's list of metrics is guarded by a lock, so `RecordRequest` can be called from multiple threads at once. `Clear()` removes all endpoints, but a request recorded at the same moment may be lost.
*   **Success Definition**: Only status codes from 200 to 299 count as successful. Redirects (3xx), client errors (4xx), and server errors (5xx) all count as errors.
*   **Retention Limit**: At most 10,000 metrics are kept per endpoint. Older entries are discarded first, so aggregates reflect only the most recent requests once the limit is reached.
*   **Percentiles and Median**: `MedianResponseTimeMs`, `P95ResponseTimeMs`, and `P99ResponseTimeMs` are computed from the sorted elapsed times using index-based selection. They are populated only by `GetEndpointMetrics`. Results from `GetEndpointMetricsForPeriod` leave these values, along with the request and response size averages, at `0`.
*   **System Aggregates**: The response-time values in `SystemMetrics` are computed from each endpoint's average, not from individual requests, so endpoints with few requests weigh the same as endpoints with many.
*   **Persistence**: Metrics are stored in memory only. Calling `Clear()` or restarting the application discards all accumulated data unless it is persisted externally.
*   **Timestamps**: All timestamps (`FirstSeenAt`, `LastSeenAt`, `SamplePeriod` basis, and the period cutoff) use UTC.
*   **Precision**: Response time values depend on the timing resolution of the caller, because the collector stores the elapsed milliseconds it is given.
