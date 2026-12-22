using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace MyWorkTodos;

/// <summary>
/// 本机 MCP 服务（Streamable HTTP，JSON-RPC over POST）。
/// 安全约束：只绑定回环地址 127.0.0.1；逐请求校验来源 IP 必须是回环地址、Host 必须是本机、
/// 带 Origin 的请求（浏览器网页发起）仅允许本机来源。不做任何身份授权。
/// </summary>
public sealed class McpServer
{
    public const int Port = 38765;
    public const string ServerName = "MyWorkTodos";
    public const string ServerVersion = "0.0.1";
    private const string LatestProtocol = "2025-06-18";
    private static readonly string[] SupportedProtocols = { "2025-06-18", "2025-03-26", "2024-11-05" };

    private static readonly JsonSerializerOptions Pretty = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private readonly TodoRepository _repo;
    private HttpListener? _listener;

    public McpServer(TodoRepository repo) => _repo = repo;

    public bool IsRunning => _listener?.IsListening == true;
    public string Endpoint => $"http://127.0.0.1:{Port}/mcp";

    /// <summary>MCP 修改了数据后触发（在线程池线程上）。</summary>
    public event Action? DataChanged;

    // ================= 生命周期 =================

    public void Start()
    {
        if (IsRunning) return;

        var listener = new HttpListener();
        listener.Prefixes.Add($"http://127.0.0.1:{Port}/");
        listener.Prefixes.Add($"http://localhost:{Port}/");
        listener.Start();
        _listener = listener;

        _ = Task.Run(() => AcceptLoop(listener));
    }

    public void Stop()
    {
        var l = _listener;
        _listener = null;
        if (l is null) return;
        try { l.Stop(); l.Close(); } catch { /* 忽略关闭时的异常 */ }
    }

    private async Task AcceptLoop(HttpListener listener)
    {
        while (listener.IsListening)
        {
            HttpListenerContext ctx;
            try { ctx = await listener.GetContextAsync(); }
            catch { break; }

            _ = Task.Run(() => HandleHttp(ctx));
        }
    }

    // ================= HTTP 层 =================

    private async Task HandleHttp(HttpListenerContext ctx)
    {
        var req = ctx.Request;
        var res = ctx.Response;
        try
        {
            // 1) 只接受来自本机的连接
            if (req.RemoteEndPoint is null || !IPAddress.IsLoopback(req.RemoteEndPoint.Address))
            {
                Reply(res, 403, "Forbidden: local access only");
                return;
            }

            // 2) Host 必须是本机（防 DNS rebinding）
            if (!IsLoopbackHost(req.Headers["Host"]))
            {
                Reply(res, 403, "Forbidden: invalid host");
                return;
            }

            // 3) 带 Origin 说明是浏览器网页发起的请求，只允许本机页面
            var origin = req.Headers["Origin"];
            if (!string.IsNullOrEmpty(origin) &&
                !(Uri.TryCreate(origin, UriKind.Absolute, out var ou) && ou.IsLoopback))
            {
                Reply(res, 403, "Forbidden: invalid origin");
                return;
            }

            var path = req.Url?.AbsolutePath.TrimEnd('/') ?? "";
            if (path != "/mcp")
            {
                Reply(res, 404, "Not found");
                return;
            }

            if (req.HttpMethod != "POST")
            {
                res.AddHeader("Allow", "POST");
                Reply(res, 405, "Method not allowed");
                return;
            }

            string body;
            using (var reader = new StreamReader(req.InputStream, Encoding.UTF8))
                body = await reader.ReadToEndAsync();

            JsonNode? response;
            try
            {
                var node = JsonNode.Parse(body);
                response = node switch
                {
                    JsonArray batch => HandleBatch(batch),
                    JsonObject => HandleMessage(node),
                    _ => RpcError(null, -32600, "Invalid Request")
                };
            }
            catch (JsonException)
            {
                response = RpcError(null, -32700, "Parse error");
            }

            if (response is null)
            {
                res.StatusCode = 202; // 通知：无返回内容
                res.Close();
                return;
            }

            var bytes = Encoding.UTF8.GetBytes(response.ToJsonString());
            res.StatusCode = 200;
            res.ContentType = "application/json; charset=utf-8";
            res.ContentLength64 = bytes.Length;
            await res.OutputStream.WriteAsync(bytes);
            res.Close();
        }
        catch
        {
            try { res.Abort(); } catch { }
        }
    }

    private static void Reply(HttpListenerResponse res, int status, string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        res.StatusCode = status;
        res.ContentType = "text/plain; charset=utf-8";
        res.ContentLength64 = bytes.Length;
        res.OutputStream.Write(bytes);
        res.Close();
    }

    private static bool IsLoopbackHost(string? hostHeader)
    {
        if (string.IsNullOrWhiteSpace(hostHeader)) return false;
        string host;
        if (hostHeader.StartsWith('['))
        {
            var end = hostHeader.IndexOf(']');
            host = end > 0 ? hostHeader[..(end + 1)] : hostHeader;
        }
        else
        {
            var i = hostHeader.LastIndexOf(':');
            host = i >= 0 ? hostHeader[..i] : hostHeader;
        }
        return host.Equals("127.0.0.1", StringComparison.Ordinal)
            || host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
            || host.Equals("[::1]", StringComparison.Ordinal);
    }

    // ================= JSON-RPC 层 =================

    private JsonNode? HandleBatch(JsonArray batch)
    {
        var results = new JsonArray();
        foreach (var item in batch)
        {
            if (item is null) continue;
            var r = HandleMessage(item);
            if (r is not null) results.Add(r);
        }
        return results.Count == 0 ? null : results;
    }

    private JsonNode? HandleMessage(JsonNode msg)
    {
        if (msg is not JsonObject obj) return RpcError(null, -32600, "Invalid Request");

        var hasId = obj.ContainsKey("id");
        var id = obj["id"]?.DeepClone();

        if (!(obj["method"] is JsonValue mv && mv.TryGetValue<string>(out var method)))
            return null; // 客户端发来的响应，忽略

        try
        {
            JsonNode? result = method switch
            {
                "initialize" => Initialize(obj["params"] as JsonObject),
                "ping" => new JsonObject(),
                "tools/list" => new JsonObject { ["tools"] = JsonNode.Parse(ToolsJson) },
                "tools/call" => CallTool(obj["params"] as JsonObject),
                _ when method.StartsWith("notifications/") => null,
                _ => throw new RpcException(-32601, $"Method not found: {method}")
            };

            if (!hasId) return null; // 通知不返回
            return new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["result"] = result ?? new JsonObject() };
        }
        catch (RpcException ex)
        {
            return hasId ? RpcError(id, ex.Code, ex.Message) : null;
        }
        catch (Exception ex)
        {
            return hasId ? RpcError(id, -32603, "Internal error: " + ex.Message) : null;
        }
    }

    private static JsonObject RpcError(JsonNode? id, int code, string message) => new()
    {
        ["jsonrpc"] = "2.0",
        ["id"] = id,
        ["error"] = new JsonObject { ["code"] = code, ["message"] = message }
    };

    private static JsonObject Initialize(JsonObject? p)
    {
        var requested = p?["protocolVersion"]?.GetValue<string>();
        var version = requested is not null && SupportedProtocols.Contains(requested) ? requested : LatestProtocol;

        return new JsonObject
        {
            ["protocolVersion"] = version,
            ["capabilities"] = new JsonObject { ["tools"] = new JsonObject { ["listChanged"] = false } },
            ["serverInfo"] = new JsonObject { ["name"] = ServerName, ["version"] = ServerVersion },
            ["instructions"] =
                "管理本机“MyWorkTodos”应用中的待办事项。每个事项的 id 是 26 位 ULID。" +
                "status 取值 pending（待处理）/ in_progress（进行中）/ done（已完成）；priority 取值 low / normal / high；due_date 格式 yyyy-MM-dd。" +
                "list_todos 只返回纯文本和 image_count；若需查看正文内嵌的图片，请调用 get_todo（默认以 MCP image 内容块返回图片）。"
        };
    }

    // ================= 工具 =================

    private sealed class RpcException(int code, string message) : Exception(message)
    {
        public int Code { get; } = code;
    }

    private sealed class ToolException(string message) : Exception(message);

    private JsonObject CallTool(JsonObject? p)
    {
        var name = p?["name"]?.GetValue<string>() ?? throw new RpcException(-32602, "Missing tool name");
        var args = p["arguments"] as JsonObject ?? new JsonObject();

        try
        {
            if (name == "get_todo")
                return GetTodo(args);

            JsonNode data = name switch
            {
                "list_todos" => ListTodos(args),
                "create_todo" => CreateTodo(args),
                "update_todo" => UpdateTodo(args),
                "set_todo_done" => SetDone(args),
                "delete_todo" => DeleteTodo(args),
                _ => throw new RpcException(-32602, $"Unknown tool: {name}")
            };
            return ToolResult(data.ToJsonString(Pretty), isError: false);
        }
        catch (ToolException ex)
        {
            return ToolResult(ex.Message, isError: true);
        }
    }

    private JsonObject GetTodo(JsonObject a)
    {
        var item = Require(a);
        var includeImages = Bool(a, "include_images") ?? true;
        var images = RtfImages.ExtractAll(item.Content);

        var json = TodoToJson(item);
        json["image_count"] = images.Count;

        var imageMeta = new JsonArray();
        for (var idx = 0; idx < images.Count; idx++)
        {
            var img = images[idx];
            imageMeta.Add((JsonNode)new JsonObject
            {
                ["index"] = idx,
                ["mime_type"] = img.MimeType,
                ["bytes"] = img.Bytes.Length
            });
        }
        json["images"] = imageMeta;

        var content = new JsonArray(
            (JsonNode)new JsonObject { ["type"] = "text", ["text"] = json.ToJsonString(Pretty) }
        );

        if (includeImages)
        {
            foreach (var img in images)
            {
                content.Add((JsonNode)new JsonObject
                {
                    ["type"] = "image",
                    ["data"] = Convert.ToBase64String(img.Bytes),
                    ["mimeType"] = img.MimeType
                });
            }
        }

        return ToolResult(content, isError: false);
    }

    private static JsonObject ToolResult(string text, bool isError) =>
        ToolResult(new JsonArray(new JsonObject { ["type"] = "text", ["text"] = text }), isError);

    private static JsonObject ToolResult(JsonArray content, bool isError) => new()
    {
        ["content"] = content,
        ["isError"] = isError
    };

    private JsonNode ListTodos(JsonObject a)
    {
        var status = (Str(a, "status") ?? "all").ToLowerInvariant();
        var keyword = Str(a, "keyword")?.Trim();
        var limit = Math.Clamp(Int(a, "limit") ?? 50, 1, 200);

        IEnumerable<TodoItem> q = _repo.GetAll();
        q = status switch
        {
            "all" => q,
            "pending" => q.Where(i => i.Status == TodoStatus.Pending),
            "in_progress" or "in-progress" or "doing" => q.Where(i => i.Status == TodoStatus.InProgress),
            "done" => q.Where(i => i.Status == TodoStatus.Done),
            _ => throw new ToolException("status 只能是 all / pending / in_progress / done")
        };
        if (!string.IsNullOrEmpty(keyword))
            q = q.Where(i => i.Title.Contains(keyword, StringComparison.OrdinalIgnoreCase)
                          || i.ContentText.Contains(keyword, StringComparison.OrdinalIgnoreCase));

        var all = q.OrderBy(i => i.IsDone)
                   .ThenByDescending(i => i.Status == TodoStatus.InProgress)
                   .ThenByDescending(i => i.Priority)
                   .ThenBy(i => i.DueDate ?? DateTime.MaxValue)
                   .ThenBy(i => i.Id, StringComparer.Ordinal)
                   .ToList();

        var items = new JsonArray();
        foreach (var i in all.Take(limit)) items.Add((JsonNode)TodoToJson(i));
        return new JsonObject { ["total"] = all.Count, ["returned"] = items.Count, ["items"] = items };
    }

    private JsonNode CreateTodo(JsonObject a)
    {
        var title = Str(a, "title")?.Trim();
        if (string.IsNullOrEmpty(title)) throw new ToolException("title 不能为空");

        var item = new TodoItem { Title = title };
        if (Str(a, "status") is { } st) ApplyStatus(item, ParseStatus(st));
        if (Str(a, "priority") is { } pr) item.Priority = ParsePriority(pr);
        if (Str(a, "due_date") is { Length: > 0 } dd) item.DueDate = ParseDate(dd);
        if (Str(a, "content") is { } content) SetContent(item, content);

        _repo.Insert(item);
        DataChanged?.Invoke();
        return TodoToJson(item);
    }

    private JsonNode UpdateTodo(JsonObject a)
    {
        var item = Require(a);

        if (a.ContainsKey("title"))
        {
            var t = Str(a, "title")?.Trim();
            if (string.IsNullOrEmpty(t)) throw new ToolException("title 不能为空");
            item.Title = t;
        }
        if (a.ContainsKey("priority")) item.Priority = ParsePriority(Str(a, "priority") ?? "");
        if (a.ContainsKey("due_date"))
        {
            var dd = Str(a, "due_date");
            item.DueDate = string.IsNullOrWhiteSpace(dd) ? null : ParseDate(dd); // 传空串/null 表示清除
        }
        if (a.ContainsKey("content")) SetContent(item, Str(a, "content") ?? "");
        if (a.ContainsKey("status")) ApplyStatus(item, ParseStatus(Str(a, "status") ?? ""));
        if (a.ContainsKey("done")) ApplyDone(item, Bool(a, "done") ?? throw new ToolException("done 必须是布尔值"));

        _repo.Update(item);
        DataChanged?.Invoke();
        return TodoToJson(item);
    }

    private JsonNode SetDone(JsonObject a)
    {
        var item = Require(a);
        ApplyDone(item, Bool(a, "done") ?? true);
        _repo.Update(item);
        DataChanged?.Invoke();
        return TodoToJson(item);
    }

    private JsonNode DeleteTodo(JsonObject a)
    {
        var item = Require(a);
        if (Bool(a, "confirm") != true)
            throw new ToolException("删除是不可恢复的物理删除。请确认后再次调用并传入 confirm=true。");

        _repo.Delete(item.Id);
        DataChanged?.Invoke();
        return new JsonObject { ["deleted"] = true, ["id"] = item.Id, ["title"] = item.Title };
    }

    // ---------- 工具辅助 ----------

    private TodoItem Require(JsonObject a)
    {
        var id = Str(a, "id")?.Trim();
        if (string.IsNullOrEmpty(id)) throw new ToolException("缺少参数 id");
        if (!Ulid.TryParse(id, out _)) throw new ToolException($"id 不是合法的 ULID：{id}");
        return _repo.Get(id) ?? throw new ToolException($"找不到 id 为 {id} 的待办事项");
    }

    private static void ApplyDone(TodoItem item, bool done) =>
        ApplyStatus(item, done ? TodoStatus.Done : TodoStatus.Pending);

    private static void ApplyStatus(TodoItem item, TodoStatus status)
    {
        if (item.Status == status) return;
        item.Status = status;
        item.CompletedAt = status == TodoStatus.Done ? DateTime.Now : null;
    }

    private static TodoStatus ParseStatus(string s) => s.Trim().ToLowerInvariant() switch
    {
        "pending" or "待处理" or "0" => TodoStatus.Pending,
        "in_progress" or "in-progress" or "doing" or "进行中" or "1" => TodoStatus.InProgress,
        "done" or "已完成" or "2" => TodoStatus.Done,
        _ => throw new ToolException("status 只能是 pending / in_progress / done")
    };

    private static void SetContent(TodoItem item, string text)
    {
        text = text.Replace("\r\n", "\n");
        item.ContentText = text.Trim();
        item.Content = string.IsNullOrWhiteSpace(text) ? "" : PlainToRtf(text);
    }

    private static Priority ParsePriority(string s) => s.Trim().ToLowerInvariant() switch
    {
        "low" or "低" or "0" => Priority.Low,
        "normal" or "普通" or "1" => Priority.Normal,
        "high" or "高" or "2" => Priority.High,
        _ => throw new ToolException("priority 只能是 low / normal / high")
    };

    private static DateTime ParseDate(string s) =>
        DateTime.TryParseExact(s.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
            ? d.Date
            : throw new ToolException("due_date 格式应为 yyyy-MM-dd");

    private static string? Str(JsonObject a, string key) =>
        a[key] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    private static int? Int(JsonObject a, string key) =>
        a[key] is JsonValue v && v.TryGetValue<int>(out var n) ? n : null;

    private static bool? Bool(JsonObject a, string key) =>
        a[key] is JsonValue v && v.TryGetValue<bool>(out var b) ? b : null;

    private static JsonObject TodoToJson(TodoItem i) => new()
    {
        ["id"] = i.Id,
        ["title"] = i.Title,
        ["content"] = i.ContentText,
        ["priority"] = i.Priority switch { Priority.High => "high", Priority.Low => "low", _ => "normal" },
        ["status"] = i.Status switch { TodoStatus.InProgress => "in_progress", TodoStatus.Done => "done", _ => "pending" },
        ["done"] = i.IsDone,
        ["due_date"] = i.DueDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        ["created_at"] = i.CreatedAt.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
        ["completed_at"] = i.CompletedAt?.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
        ["image_count"] = RtfImages.Count(i.Content)
    };

    /// <summary>把纯文本转成 RTF，供应用内富文本编辑器显示。</summary>
    private static string PlainToRtf(string text)
    {
        var sb = new StringBuilder(@"{\rtf1\ansi\ansicpg936\deff0{\fonttbl{\f0\fnil Segoe UI;}}\viewkind4\uc1\pard\f0\fs21 ");
        foreach (var c in text)
        {
            switch (c)
            {
                case '\\': sb.Append(@"\\"); break;
                case '{': sb.Append(@"\{"); break;
                case '}': sb.Append(@"\}"); break;
                case '\n': sb.Append("\\par\n"); break;
                case '\r': break;
                case '\t': sb.Append(@"\tab "); break;
                default:
                    if (c < 32) break;
                    if (c < 128) sb.Append(c);
                    else sb.Append(@"\u").Append((short)c).Append('?');
                    break;
            }
        }
        sb.Append('}');
        return sb.ToString();
    }

    // ================= 工具清单 =================

    private const string ToolsJson = """
    [
      {
        "name": "list_todos",
        "description": "列出待办事项。默认返回全部，按“进行中/待处理优先、优先级高优先、截止日期近优先”排序。仅返回纯文本正文和 image_count，如需查看内嵌图片请调用 get_todo。",
        "inputSchema": {
          "type": "object",
          "properties": {
            "status": { "type": "string", "enum": ["all", "pending", "in_progress", "done"], "description": "筛选状态，默认 all（pending=待处理，in_progress=进行中，done=已完成）" },
            "keyword": { "type": "string", "description": "按标题和正文关键字过滤（不区分大小写）" },
            "limit": { "type": "integer", "description": "最多返回条数，默认 50，最大 200" }
          }
        }
      },
      {
        "name": "get_todo",
        "description": "按 id 获取一个待办事项的详情。若正文包含内嵌图片，默认同时以 MCP image 内容块返回这些图片。",
        "inputSchema": {
          "type": "object",
          "properties": {
            "id": { "type": "string", "description": "待办 ID（26 位 ULID）" },
            "include_images": { "type": "boolean", "description": "是否同时返回正文中的图片，默认 true" }
          },
          "required": ["id"]
        }
      },
      {
        "name": "create_todo",
        "description": "新建一个待办事项，返回创建后的事项（含 id）。",
        "inputSchema": {
          "type": "object",
          "properties": {
            "title": { "type": "string", "description": "标题" },
            "content": { "type": "string", "description": "纯文本正文（可选）" },
            "status": { "type": "string", "enum": ["pending", "in_progress", "done"], "description": "状态，默认 pending（待处理）" },
            "priority": { "type": "string", "enum": ["low", "normal", "high"], "description": "优先级，默认 normal" },
            "due_date": { "type": "string", "description": "截止日期，格式 yyyy-MM-dd（可选）" }
          },
          "required": ["title"]
        }
      },
      {
        "name": "update_todo",
        "description": "修改待办事项，只更新传入的字段。注意：传入 content 会用纯文本替换原富文本正文（原有图片和格式会丢失）。due_date 传空字符串可清除截止日期。",
        "inputSchema": {
          "type": "object",
          "properties": {
            "id": { "type": "string", "description": "待办 ID（26 位 ULID）" },
            "title": { "type": "string" },
            "content": { "type": "string", "description": "纯文本正文" },
            "priority": { "type": "string", "enum": ["low", "normal", "high"] },
            "due_date": { "type": "string", "description": "yyyy-MM-dd；空字符串表示清除" },
            "status": { "type": "string", "enum": ["pending", "in_progress", "done"], "description": "状态：pending（待处理）/ in_progress（进行中）/ done（已完成）" },
            "done": { "type": "boolean", "description": "兼容旧参数：是否已完成（true=done，false=pending）" }
          },
          "required": ["id"]
        }
      },
      {
        "name": "set_todo_done",
        "description": "把待办事项标记为已完成或待处理。",
        "inputSchema": {
          "type": "object",
          "properties": {
            "id": { "type": "string", "description": "待办 ID（26 位 ULID）" },
            "done": { "type": "boolean", "description": "默认 true" }
          },
          "required": ["id"]
        }
      },
      {
        "name": "delete_todo",
        "description": "物理删除一个待办事项，不可恢复。必须传 confirm=true 才会执行。",
        "inputSchema": {
          "type": "object",
          "properties": {
            "id": { "type": "string", "description": "待办 ID（26 位 ULID）" },
            "confirm": { "type": "boolean", "description": "必须为 true 才会真正删除" }
          },
          "required": ["id", "confirm"]
        }
      }
    ]
    """;
}
