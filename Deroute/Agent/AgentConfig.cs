using System;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace DerouteSharp.Agent
{
	public class AgentApiConfig
	{
		public bool Enabled { get; set; }
		public int Port { get; set; }
		public string ApiKey { get; set; }

		public const int DefaultPort = 43127;

		public AgentApiConfig()
		{
			Port = DefaultPort;
			ApiKey = "";
		}

		public AgentApiConfig Clone()
		{
			return new AgentApiConfig { Enabled = Enabled, Port = Port, ApiKey = ApiKey };
		}

		public string Endpoint
		{
			get
			{
				return string.Format(CultureInfo.InvariantCulture, "http://127.0.0.1:{0}/api/agent/v1", Port);
			}
		}

		public string BuildConnectionInfo()
		{
			string key = ApiKey ?? "";
			return "Deroute Agent API\n" +
				"Endpoint: " + Endpoint + "\n" +
				"Authorization: Bearer " + key + "\n";
		}
	}

	public static class AgentPaths
	{
		private const string DataDirEnvVar = "DEROUTE_AGENT_DATA";

		/// <summary>
		/// %LOCALAPPDATA%\Deroute\Agents by default. DEROUTE_AGENT_DATA overrides the directory.
		/// </summary>
		public static string DataDirectory
		{
			get
			{
				string custom = Environment.GetEnvironmentVariable(DataDirEnvVar);
				if (!string.IsNullOrWhiteSpace(custom))
					return Path.GetFullPath(custom);

				return Path.Combine(
					Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
					"Deroute", "Agents");
			}
		}

		public static string ConfigFile
		{
			get { return Path.Combine(DataDirectory, "api.json"); }
		}

		public static string QueueFile
		{
			get { return Path.Combine(DataDirectory, "queue.json"); }
		}
	}

	public static class AgentConfigStore
	{
		public static AgentApiConfig Load()
		{
			string path = AgentPaths.ConfigFile;
			AgentApiConfig config = null;

			try
			{
				if (File.Exists(path))
				{
					config = AgentJson.Deserialize<AgentApiConfig>(File.ReadAllText(path, Encoding.UTF8));
				}
			}
			catch
			{
				config = null;
				TryBackup(path);
			}

			if (config == null)
				config = new AgentApiConfig();

			if (config.Port < 1024 || config.Port > 65535)
				config.Port = AgentApiConfig.DefaultPort;

			if (string.IsNullOrWhiteSpace(config.ApiKey))
				config.ApiKey = GenerateApiKey();

			try
			{
				Save(config);
			}
			catch
			{
				// The settings form will show the error on an attempt to apply the settings.
			}

			return config;
		}

		public static void Save(AgentApiConfig config)
		{
			if (config == null)
				throw new ArgumentNullException("config");
			if (config.Port < 1024 || config.Port > 65535)
				throw new ArgumentException("Port must be in range 1024..65535.");
			if (string.IsNullOrWhiteSpace(config.ApiKey))
				throw new ArgumentException("API key must not be empty.");

			string path = AgentPaths.ConfigFile;
			Directory.CreateDirectory(AgentPaths.DataDirectory);

			string json = AgentJson.Serialize(config);
			string temp = path + ".tmp";
			File.WriteAllText(temp, json, new UTF8Encoding(false));

			if (File.Exists(path))
			{
				try
				{
					File.Replace(temp, path, null);
				}
				catch
				{
					File.Copy(temp, path, true);
					File.Delete(temp);
				}
			}
			else
			{
				File.Move(temp, path);
			}
		}

		private static void TryBackup(string path)
		{
			try
			{
				if (File.Exists(path))
					File.Copy(path, path + ".corrupt-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture), true);
			}
			catch
			{
			}
		}

		public static string GenerateApiKey()
		{
			byte[] bytes = new byte[24];
			using (var rng = RandomNumberGenerator.Create())
			{
				rng.GetBytes(bytes);
			}

			var sb = new StringBuilder("dr_");
			for (int i = 0; i < bytes.Length; i++)
				sb.Append(bytes[i].ToString("x2", CultureInfo.InvariantCulture));
			return sb.ToString();
		}

		/// <summary>
		/// Compares two secrets without exiting on the first differing character.
		/// </summary>
		public static bool FixedTimeEquals(string a, string b)
		{
			if (a == null || b == null)
				return false;

			byte[] ba = Encoding.UTF8.GetBytes(a);
			byte[] bb = Encoding.UTF8.GetBytes(b);
			int diff = ba.Length ^ bb.Length;
			int len = Math.Max(ba.Length, bb.Length);

			for (int i = 0; i < len; i++)
			{
				byte x = i < ba.Length ? ba[i] : (byte)0;
				byte y = i < bb.Length ? bb[i] : (byte)0;
				diff |= x ^ y;
			}

			return diff == 0;
		}
	}
}
