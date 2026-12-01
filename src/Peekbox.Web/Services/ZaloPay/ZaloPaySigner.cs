using System.Security.Cryptography;
using System.Text;

namespace Peekbox.Web.Services.ZaloPay;

// The three signatures of ZaloPay's v2 API (decision 2026-11-30). They are three different recipes and each has its own method,
// on purpose: crossing them is the easy mistake. All three are HMAC-SHA256, written as lower-case hex.
//   create   key1 over  app_id|app_trans_id|app_user|amount|app_time|embed_data|item
//   query    key1 over  app_id|app_trans_id|key1           (key1 is inside the signed text as well, as ZaloPay's spec says)
//   callback key2 over  the raw "data" text ZaloPay sent, checked in constant time
public static class ZaloPaySigner
{
    public static string Create(ZaloPayOptions options, string appTransId, string appUser, long amount, long appTime, string embedData, string item) =>
        Hmac(options.Key1, $"{options.AppId}|{appTransId}|{appUser}|{amount}|{appTime}|{embedData}|{item}");

    public static string Query(ZaloPayOptions options, string appTransId) =>
        Hmac(options.Key1, $"{options.AppId}|{appTransId}|{options.Key1}");

    public static string Callback(ZaloPayOptions options, string data) => Hmac(options.Key2, data);

    // True when "mac" is the callback signature of "data". Not equal, not hex, wrong length: false, and never an exception.
    public static bool CallbackIsValid(ZaloPayOptions options, string data, string mac)
    {
        byte[] given;
        try
        {
            given = Convert.FromHexString(mac);
        }
        catch (FormatException)
        {
            return false;
        }

        return CryptographicOperations.FixedTimeEquals(given, Convert.FromHexString(Callback(options, data)));
    }

    private static string Hmac(string key, string text) =>
        Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(key), Encoding.UTF8.GetBytes(text)));
}
