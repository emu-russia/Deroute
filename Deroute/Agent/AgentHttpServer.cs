using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;

namespace DerouteSharp.Agent
{
	public sealed class AgentHttpRequest
	{
		public string Method { get; set; }
		public string Path { get; set; }
		public string RawQuery { get; set; }
		public Dictionary<string, string> Query { get; private set; }
		public Dictionary<string, string> Headers { get; private set; }
		public byte[] Body { get; set; }

		public AgentHttpRequest()
		{
			Query = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
			Headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
			Body = new byte[0];
		}

		public string BodyText
		{
			get { return Encoding.UTF8.GetString(Body ?? new byte[0]); }
		}

		public string GetHeader(string name)
		{
			string value;
			if (Headers.TryGetValue(name, out value))
				return value;
			return null;
		}

		public string GetQuery(string name)
		{
			string value;
			if (Query.TryGetValue(name, out value))
				return value;
			return null;
		}
	}

	public sealed class AgentHttpResponse
	{
		public int StatusCode { get; set; }
		public string ContentType { get; set; }
		public byte[] Body { get; set; }
		public Dictionary<string, string> Headers { get; private set; }

		public AgentHttpResponse()
		{
			StatusCode = 200;
			ContentType = "application/json; charset=utf-8";
			Body = new byte[0];
			Headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
		}

		public static AgentHttpResponse Json(int statusCode, object payload)
		{
			return new AgentHttpResponse
			{
				StatusCode = statusCode,
				ContentType = "application/json; charset=utf-8",
				Body = Encoding.UTF8.GetBytes(AgentJson.Serialize(payload)),
			};
		}

		public static AgentHttpResponse Error(int statusCode, string message)
		{
			return Json(statusCode, new Dictionary<string, object>
			{
				{ "ok", false },
				{ "error", message ?? "Request failed." },
			});
		}

		public static AgentHttpResponse Binary(int statusCode, string contentType, byte[] body, Dictionary<string, string> headers)
		{
			var response = new AgentHttpResponse
			{
				StatusCode = statusCode,
				ContentType = contentType,
				Body = body ?? new byte[0],
			};
			if (headers != null)
			{
				foreach (var pair in headers)
					response.Headers[pair.Key] = pair.Value;
			}
			return response;
		}
	}

	/// <summary>
	/// Minimal HTTP/1.1 server over loopback TcpListener. Using TcpListener instead of HttpListener
	/// avoids the Windows URL ACL (http.sys) requirement for non-admin users.
	/// </summary>
	public sealed class AgentHttpServer : IDisposable
	{
		private const int MaxHeaderBytes = 64 * 1024;
		private const int MaxBodyBytes = 8 * 1024 * 1024;

		private readonly int port;
		private readonly Func<AgentHttpRequest, AgentHttpResponse> handler;
		private readonly ConcurrentDictionary<TcpClient, byte> clients = new ConcurrentDictionary<TcpClient, byte>();

		private TcpListener listener;
		private volatile bool running;
		private Task acceptTask;

		public AgentHttpServer(int port, Func<AgentHttpRequest, AgentHttpResponse> handler)
		{
			this.port = port;
			this.handler = handler;
		}

		public bool IsRunning
		{
			get { return running; }
		}

		public int Port
		{
			get { return port; }
		}

		/// <summary>
		/// Binds the loopback port and starts accepting requests. Binding errors are thrown to the caller.
		/// </summary>
		public void Start()
		{
			if (running)
				throw new InvalidOperationException("Server is already running.");

			var l = new TcpListener(IPAddress.Loopback, port);
			l.Start(32);
			listener = l;
			running = true;
			acceptTask = Task.Run((Func<Task>)AcceptLoopAsync);
		}

		public void Stop()
		{
			running = false;
			TcpListener l = listener;
			listener = null;

			if (l != null)
			{
				try { l.Stop(); }
				catch { }
			}

			foreach (TcpClient client in clients.Keys)
			{
				try { client.Close(); }
				catch { }
			}
			clients.Clear();
		}

		public void Dispose()
		{
			Stop();
		}

		private async Task AcceptLoopAsync()
		{
			while (running)
			{
				TcpClient client;
				try
				{
					client = await listener.AcceptTcpClientAsync().ConfigureAwait(false);
				}
				catch (ObjectDisposedException)
				{
					break;
				}
				catch (SocketException)
				{
					if (!running)
						break;
					continue;
				}
				catch
				{
					if (!running)
						break;
					continue;
				}

				clients[client] = 1;
				_ = Task.Run(() => HandleClient(client));
			}
		}

		private void HandleClient(TcpClient client)
		{
			try
			{
				using (client)
				{
					try { client.NoDelay = true; }
					catch { }

					using (NetworkStream network = client.GetStream())
					{
						network.ReadTimeout = 30000;
						network.WriteTimeout = 30000;

						AgentHttpRequest request;
						using (var buffered = new BufferedStream(network, 8192))
						{
							try
							{
								request = ReadRequest(buffered, network);
							}
							catch (HttpReadException ex)
							{
								TryWrite(network, AgentHttpResponse.Error(ex.StatusCode, ex.Message));
								return;
							}
							catch (IOException)
							{
								return;
							}
							catch (SocketException)
							{
								return;
							}
							catch (ObjectDisposedException)
							{
								return;
							}

							if (request == null)
								return;

							AgentHttpResponse response;
							try
							{
								response = handler(request);
								if (response == null)
									response = AgentHttpResponse.Error(500, "Empty response from request handler.");
							}
							catch (Exception ex)
							{
								response = AgentHttpResponse.Error(500, "Internal server error: " + ex.Message);
							}

							TryWrite(network, response);
						}
					}
				}
			}
			catch
			{
				// Connection errors are expected when clients disconnect or the server is stopping.
			}
			finally
			{
				byte _;
				clients.TryRemove(client, out _);
				try { client.Close(); }
				catch { }
			}
		}

		private static void TryWrite(Stream stream, AgentHttpResponse response)
		{
			try
			{
				WriteResponse(stream, response);
			}
			catch
			{
			}
		}

		private static AgentHttpRequest ReadRequest(Stream input, Stream outputFor100)
		{
			int total = 0;
			string requestLine = ReadHeaderLine(input, ref total);
			if (requestLine == null)
				return null;
			if (requestLine.Length == 0)
				throw new HttpReadException(400, "Empty HTTP request line.");

			string[] parts = requestLine.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
			if (parts.Length < 3)
				throw new HttpReadException(400, "Malformed HTTP request line.");

			var request = new AgentHttpRequest();
			request.Method = parts[0].ToUpperInvariant();

			while (true)
			{
				string line = ReadHeaderLine(input, ref total);
				if (line == null)
					throw new HttpReadException(400, "Unexpected end of HTTP headers.");
				if (line.Length == 0)
					break;

				int colon = line.IndexOf(':');
				if (colon <= 0)
					continue;

				string name = line.Substring(0, colon).Trim();
				string value = line.Substring(colon + 1).Trim();
				request.Headers[name] = value;
			}

			ParseTarget(parts[1], request);

			string transferEncoding;
			if (request.Headers.TryGetValue("Transfer-Encoding", out transferEncoding) &&
				!string.IsNullOrEmpty(transferEncoding) &&
				!string.Equals(transferEncoding, "identity", StringComparison.OrdinalIgnoreCase))
			{
				throw new HttpReadException(400, "Transfer-Encoding is not supported. Send the body with Content-Length.");
			}

			int contentLength = 0;
			string lengthText;
			if (request.Headers.TryGetValue("Content-Length", out lengthText))
			{
				if (!int.TryParse(lengthText, NumberStyles.Integer, CultureInfo.InvariantCulture, out contentLength) || contentLength < 0)
					throw new HttpReadException(400, "Invalid Content-Length header.");
				if (contentLength > MaxBodyBytes)
					throw new HttpReadException(413, "Request body is too large (max " + MaxBodyBytes + " bytes).");
			}

			string expect;
			if (request.Headers.TryGetValue("Expect", out expect) &&
				string.Equals(expect, "100-continue", StringComparison.OrdinalIgnoreCase))
			{
				byte[] cont = Encoding.ASCII.GetBytes("HTTP/1.1 100 Continue\r\n\r\n");
				outputFor100.Write(cont, 0, cont.Length);
				outputFor100.Flush();
			}

			if (contentLength > 0)
			{
				byte[] body = new byte[contentLength];
				int readTotal = 0;
				while (readTotal < contentLength)
				{
					int read = input.Read(body, readTotal, contentLength - readTotal);
					if (read <= 0)
						throw new HttpReadException(400, "Unexpected end of HTTP request body.");
					readTotal += read;
				}
				request.Body = body;
			}

			return request;
		}

		private static string ReadHeaderLine(Stream stream, ref int total)
		{
			var sb = new StringBuilder();

			while (true)
			{
				int b = stream.ReadByte();
				if (b < 0)
				{
					if (sb.Length == 0)
						return null;
					throw new HttpReadException(400, "Unexpected end of HTTP headers.");
				}

				total++;
				if (total > MaxHeaderBytes)
					throw new HttpReadException(431, "HTTP headers are too large.");

				if (b == '\n')
					break;
				if (b != '\r')
					sb.Append((char)b);
			}

			return sb.ToString();
		}

		private static void ParseTarget(string target, AgentHttpRequest request)
		{
			string rawPath;
			string rawQuery;

			Uri absolute;
			if (Uri.TryCreate(target, UriKind.Absolute, out absolute) &&
				(absolute.Scheme == Uri.UriSchemeHttp || absolute.Scheme == Uri.UriSchemeHttps))
			{
				rawPath = absolute.AbsolutePath;
				rawQuery = absolute.Query;
				if (rawQuery.StartsWith("?"))
					rawQuery = rawQuery.Substring(1);
			}
			else
			{
				int q = target.IndexOf('?');
				if (q >= 0)
				{
					rawPath = target.Substring(0, q);
					rawQuery = target.Substring(q + 1);
				}
				else
				{
					rawPath = target;
					rawQuery = "";
				}
			}

			if (string.IsNullOrEmpty(rawPath))
				rawPath = "/";

			try
			{
				request.Path = Uri.UnescapeDataString(rawPath);
			}
			catch
			{
				request.Path = rawPath;
			}
			request.RawQuery = rawQuery ?? "";

			if (string.IsNullOrEmpty(rawQuery))
				return;

			foreach (string part in rawQuery.Split('&'))
			{
				if (part.Length == 0)
					continue;
				int eq = part.IndexOf('=');
				string key = eq >= 0 ? part.Substring(0, eq) : part;
				string value = eq >= 0 ? part.Substring(eq + 1) : "";
				key = Uri.UnescapeDataString(key.Replace('+', ' '));
				value = Uri.UnescapeDataString(value.Replace('+', ' '));
				request.Query[key] = value;
			}
		}

		private static void WriteResponse(Stream stream, AgentHttpResponse response)
		{
			byte[] body = response.Body ?? new byte[0];

			var sb = new StringBuilder();
			sb.Append("HTTP/1.1 ").Append(response.StatusCode.ToString(CultureInfo.InvariantCulture)).Append(' ')
				.Append(ReasonPhrase(response.StatusCode)).Append("\r\n");
			sb.Append("Content-Type: ").Append(response.ContentType ?? "application/octet-stream").Append("\r\n");
			sb.Append("Content-Length: ").Append(body.Length.ToString(CultureInfo.InvariantCulture)).Append("\r\n");
			sb.Append("Connection: close\r\n");
			sb.Append("Cache-Control: no-store\r\n");
			sb.Append("Server: Deroute-Agent-API\r\n");
			sb.Append("Date: ").Append(DateTime.UtcNow.ToString("R", CultureInfo.InvariantCulture)).Append("\r\n");

			if (response.Headers != null)
			{
				foreach (var pair in response.Headers)
					sb.Append(pair.Key).Append(": ").Append(pair.Value).Append("\r\n");
			}

			sb.Append("\r\n");
			byte[] headerBytes = Encoding.ASCII.GetBytes(sb.ToString());
			stream.Write(headerBytes, 0, headerBytes.Length);
			if (body.Length > 0)
				stream.Write(body, 0, body.Length);
			stream.Flush();
		}

		private static string ReasonPhrase(int statusCode)
		{
			switch (statusCode)
			{
				case 200: return "OK";
				case 201: return "Created";
				case 204: return "No Content";
				case 400: return "Bad Request";
				case 401: return "Unauthorized";
				case 403: return "Forbidden";
				case 404: return "Not Found";
				case 405: return "Method Not Allowed";
				case 409: return "Conflict";
				case 413: return "Payload Too Large";
				case 415: return "Unsupported Media Type";
				case 431: return "Request Header Fields Too Large";
				case 500: return "Internal Server Error";
				case 503: return "Service Unavailable";
				default: return "Status";
			}
		}

		private sealed class HttpReadException : Exception
		{
			public int StatusCode { get; private set; }

			public HttpReadException(int statusCode, string message) : base(message)
			{
				StatusCode = statusCode;
			}
		}
	}
}
