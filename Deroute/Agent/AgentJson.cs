using System;
using System.Collections.Generic;
using System.Web.Script.Serialization;

namespace DerouteSharp.Agent
{
	public static class AgentJson
	{
		private static JavaScriptSerializer CreateSerializer()
		{
			return new JavaScriptSerializer
			{
				MaxJsonLength = int.MaxValue,
				RecursionLimit = 100,
			};
		}

		public static string Serialize(object value)
		{
			return CreateSerializer().Serialize(value);
		}

		public static object DeserializeObject(string json)
		{
			return CreateSerializer().DeserializeObject(json);
		}

		public static T Deserialize<T>(string json)
		{
			return CreateSerializer().Deserialize<T>(json);
		}

		/// <summary>
		/// Parses a JSON object body. Throws AgentApiException (400) on malformed input.
		/// </summary>
		public static Dictionary<string, object> ParseObject(string json)
		{
			if (string.IsNullOrWhiteSpace(json))
				throw new AgentApiException(400, "JSON request body is required.");

			json = json.TrimStart('\uFEFF');

			object parsed;
			try
			{
				parsed = DeserializeObject(json);
			}
			catch (Exception ex)
			{
				throw new AgentApiException(400, "Invalid JSON: " + ex.Message);
			}

			var dict = parsed as Dictionary<string, object>;
			if (dict == null)
				throw new AgentApiException(400, "JSON request body must be an object.");

			return dict;
		}

		/// <summary>
		/// Case-insensitive dictionary lookup. Returns false only if the key is absent
		/// (a value of null still returns true).
		/// </summary>
		public static bool TryGet(IDictionary<string, object> dict, string key, out object value)
		{
			value = null;
			if (dict == null)
				return false;

			if (dict.TryGetValue(key, out value))
				return true;

			foreach (var pair in dict)
			{
				if (string.Equals(pair.Key, key, StringComparison.OrdinalIgnoreCase))
				{
					value = pair.Value;
					return true;
				}
			}

			return false;
		}

		public static string Shorten(string text, int maxLength)
		{
			if (string.IsNullOrEmpty(text))
				return "";
			string oneLine = text.Replace("\r", " ").Replace("\n", " ").Trim();
			if (oneLine.Length <= maxLength)
				return oneLine;
			return oneLine.Substring(0, Math.Max(0, maxLength - 1)) + "…";
		}
	}
}
