// World Conquer Online Project 2.5517 - Phoenix Project Based
// This project has been created by Felipe Vieira Vendramini
// Source Infrastructure based on Phoenix Source, written by Gareth Jensen
// This source is targeted to Conquer Online, client version 5517
// 
// Computer User: Felipe Vieira
// File Created by:  Felipe Vieira Vendramini 
// zfserver v2.5517 - LoginServer - Login Packet Handler.cs
// Last Edit: 2016/11/23 10:21
// Created: 2016/11/23 10:02

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using DB.Entities;
using DB.Repositories;
using LoginServer.Structures;
using ServerCore.Common;
using ServerCore.Common.Enums;
using ServerCore.Networking.Packets;
using ServerCore.Security;

namespace LoginServer.Network
{
    public class LoginPacketHandler
    {
        #region 1052 - Authentication Complete
        [PacketHandlerType(PacketType.MSG_CONNECT)]
        public void HandleAuthenticationComplete(Client pClient, byte[] pBuffer)
        {
            MsgConnect pMsg = new MsgConnect(pBuffer);

        }
        #endregion
        #region 1086 - Authentication Request
        [PacketHandlerType(PacketType.MSG_ACCOUNT1)]
        public void ProcessMsgAuth(Client pClient, byte[] pMsg)
        {
            if (pClient != null && pClient.Packet != null) // check if it's alright
            {
                byte[] pPacket = pClient.Packet;
                var pType = (PacketType)BitConverter.ToInt16(pPacket, 2);

                if (BitConverter.ToUInt16(pPacket, 0) == 276 &&
                    (pType == PacketType.MSG_ACCOUNT1))
                {
                    byte[] rawPwEncrypted = new byte[16];
                    Buffer.BlockCopy(pPacket, 132, rawPwEncrypted, 0, 16);
                    int authSeed = pClient.IpAddress.GetHashCode();
                    var pRequest = new MsgAccount(pPacket, authSeed);

                    // tells the console that the user x is trying to login on server y
                    ServerKernel.Log.SaveLog(string.Format("User [{0}] is trying to login on server [{1}].",
                        pRequest.Account, pRequest.Server), false, "Login_Server");

                    // let's check if user is spamming login requests
                    LoginAttemptRecord pLogin = null;
                    if (!ServerKernel.LoginAttemptRecords.TryGetValue(pClient.IpAddress, out pLogin))
                    {
                        pLogin = new LoginAttemptRecord(pClient.IpAddress);
                        ServerKernel.LoginAttemptRecords.TryAdd(pLogin.IpAddress, pLogin);
                    }

                    if (!pLogin.Enabled) // user spamming login?
                    {
                        pClient.Send(new MsgConnectEx(RejectionType.MAXIMUM_LOGIN_ATTEMPTS));
                        ServerKernel.Log.SaveLog(
                            string.Format("User [{0}] has passport denied due to exceeding login limit on IP [{1}].",
                                pRequest.Account, pClient.IpAddress), true, "Login_Server");
                        pClient.Disconnect();
                        return;
                    }

                    DbAccount pUser = new AccountRepository().SearchByName(pRequest.Account); // fetch user information
                    if (pUser != null) // user exists?
                    {
                        // yes
                        pClient.Account = pUser;

                        string matchedMode;
                        string pwDiag;
                        if (!VerifyPasswordCandidates(rawPwEncrypted, pRequest.Account, authSeed, pRequest.Password, pUser.Password, out matchedMode, out pwDiag))
                        {
                            // invalid pw
                            pClient.Send(new MsgConnectEx(RejectionType.INVALID_PASSWORD));
                            ServerKernel.Log.SaveLog(
                                string.Format("User [{0}] entered an invalid password [{1}] ({2}).", pUser.Username,
                                    pClient.IpAddress, pwDiag), true, "LoginServer");
                            pClient.Disconnect();
                            return;
                        }
                        if (matchedMode != "rc5_seed+nd")
                        {
                            ServerKernel.Log.SaveLog(
                                string.Format("User [{0}] authenticated via fallback cipher [{1}].", pUser.Username, matchedMode),
                                false, "Login_Server");
                        }

                        if (pUser.Lock > 0) // user is banned?
                        {
                            if (pUser.Lock >= 3 || pUser.LockExpire == 0 || UnixTimestamp.Timestamp() < pUser.LockExpire)
                            {
                                // banned
                                pClient.Send(new MsgConnectEx(RejectionType.ACCOUNT_BANNED));
                                ServerKernel.Log.SaveLog(
                                    string.Format("User [{0}] has passport denied due to account lock status.",
                                        pUser.Username), true, "LoginServer");
                                pClient.Disconnect();
                                return;
                            }
                        }

                        //if (pUser.Lock == 2) // user has activated account?
                        //{
                        //    pClient.Send(new MsgConnectEx(RejectionType.ACCOUNT_NOT_ACTIVATED));
                        //    ServerKernel.Log.SaveLog(
                        //        string.Format("User [{0}] has passport denied due to account inactive status.",
                        //            pUser.Username), true, "LoginServer");

                        //    pClient.Disconnect();
                        //    return;
                        //}

                        // temporary just to leave people join using any server
                        GameServer pServer = ServerKernel.OnlineServers.Values.FirstOrDefault();
                        if (pServer == null)//!ServerKernel.OnlineServers.TryGetValue(pRequest.Server, out pServer))
                        // server is not online
                        {
                            pClient.Send(new MsgConnectEx(RejectionType.SERVER_MAINTENANCE));
                            ServerKernel.Log.SaveLog(
                                string.Format("User [{0}] tried to login on a invalid server [{1}].", pUser.Username,
                                    pRequest.Server), true, "LoginServer");

                            pClient.Disconnect();
                            return;
                        }

                        uint dwHash = (uint)ThreadSafeRandom.RandGet(1000, int.MaxValue);

                        var pTransferCipher = new TransferCipher(ServerKernel.LoginTransferKey,
                            ServerKernel.LoginTransferSalt, pClient.IpAddress);
                        var pCrypto = pTransferCipher.Encrypt(new[] { pUser.Identity, dwHash });

                        string szAddress = "127.0.0.1";
                        if (!pServer.IpAddress.StartsWith("127") && pServer.IpAddress != "localhost")
                            szAddress = pServer.IpAddress;

                        pServer.Send(new MsgUsrLogin(pUser.Identity, dwHash) { IpAddress = pClient.IpAddress });

                        pClient.Send(new MsgConnectEx(pCrypto[0], pCrypto[1], szAddress, 5816));
                        ServerKernel.Log.SaveLog(string.Format("User [{0}] has successfully logged into {1}({2}:{3}).",
                            pUser.Username, pRequest.Server, szAddress, pServer.GamePort), true, "Login_Server", LogType.MESSAGE);

                        pUser.LastLogin = UnixTimestamp.Timestamp();
                        new AccountRepository().SaveOrUpdate(pUser);
                        return;
                    }
                    else
                    {
                        // no
                        pClient.Send(new MsgConnectEx(RejectionType.INVALID_PASSWORD));
                        ServerKernel.Log.SaveLog(
                            string.Format("User [{0}] doesn't exist. Connection [{1}].", pRequest.Account,
                                pClient.IpAddress), true, "Login_Server");
                    }
                }
                else
                {
                    pClient.Send(new MsgConnectEx(RejectionType.INVALID_AUTHENTICATION_PROTOCOL));
                    ServerKernel.Log.SaveLog(string.Format("User has tried to connect with an invalid protocol at {0}.", pClient.IpAddress));
                }

                pClient.Disconnect();
            }
        }
        #endregion
        #region 1100 - Mac Address
        [PacketHandlerType(PacketType.MSG_PC_NUM)]
        public void ProcessMacAddress(Client pClient, byte[] pBuffer)
        {
            var pMsg = new MsgMacAddr(pBuffer);
            new LoginRcdRepository().SaveOrUpdate(new DbLoginRcd
            {
                UserIdentity = pClient.Account.Identity,
                IpAddress = pClient.IpAddress,
                MacAddress = pMsg.MacAddress,
                LoginTime = UnixTimestamp.Timestamp(),
                ResourceSource = "2"
            });

            DbAccount pUser = new AccountRepository().SearchByIdentity(pClient.Account.Identity); // fetch user information
            if (pUser != null)
            {
                pUser.MacAddress = pMsg.MacAddress;
                new AccountRepository().SaveOrUpdate(pUser);
            }
        }
        #endregion

        /// <summary>
        /// This function reports a missing packet handler to the console. It writes the length and type of the
        /// packet, then a packet dump to the console.
        /// </summary>
        /// <param name="packet">The packet buffer being reported.</param>
        public static void Report(byte[] packet)
        {
            ushort length = BitConverter.ToUInt16(packet, 0);
            ushort identity = BitConverter.ToUInt16(packet, 2);

            // Print the packet and the packet header:
            ServerKernel.Log.SaveLog(String.Format("Missing Packet Handler: {0} (Length: {1})", identity, length), true, "missing_packet", LogType.DEBUG);
            string aPacket = "";

            for (int index = 0; index < length; index++)
                aPacket += String.Format("{0:X2} ", packet[index]);

            ServerKernel.Log.SaveLog(aPacket, true, "missing_packet", LogType.DEBUG);
        }

        private static bool VerifyPasswordCandidates(
            byte[] rawEncrypted,
            string accountName,
            int authSeed,
            string decodedPassword,
            string expectedHash,
            out string matchedMode,
            out string diagSummary)
        {
            var candidateFactories = new KeyValuePair<string, Func<string>>[]
            {
                new KeyValuePair<string, Func<string>>("rc5_seed+nd", () => NormalizeNumpadPassword(decodedPassword)),
                new KeyValuePair<string, Func<string>>("rc5_static+nd", () => NormalizeNumpadPassword(DecryptBlock(rawEncrypted, false, true, authSeed, accountName))),
                new KeyValuePair<string, Func<string>>("rc5_seed", () => DecryptBlock(rawEncrypted, true, false, authSeed, accountName)),
                new KeyValuePair<string, Func<string>>("rc5_static", () => DecryptBlock(rawEncrypted, false, false, authSeed, accountName))
            };

            var diagParts = new List<string>(candidateFactories.Length);
            foreach (var entry in candidateFactories)
            {
                string pw = string.Empty;
                try
                {
                    pw = entry.Value() ?? string.Empty;
                }
                catch
                {
                    pw = string.Empty;
                }
                bool isAscii = pw.Length > 0 && pw.All(c => c >= 32 && c <= 126);
                diagParts.Add(string.Format("{0}:len={1},ascii={2}", entry.Key, pw.Length, isAscii));

                if (!string.IsNullOrEmpty(pw) && WhirlpoolHash.Hash(pw) == expectedHash)
                {
                    matchedMode = entry.Key;
                    diagSummary = string.Join(";", diagParts);
                    return true;
                }
            }

            matchedMode = string.Empty;
            diagSummary = string.Join(";", diagParts);
            return false;
        }

        private static string DecryptBlock(byte[] rawEncrypted, bool useSeed, bool useNetDragon, int authSeed, string accountName)
        {
            var buffer = new byte[rawEncrypted.Length];
            Buffer.BlockCopy(rawEncrypted, 0, buffer, 0, rawEncrypted.Length);

            var rc5 = useSeed ? new RivestCipher5(authSeed) : new RivestCipher5();
            rc5.Decrypt(buffer);

            if (useNetDragon)
                new NetDragonPasswordCipher(accountName).Decrypt(buffer);

            int end = Array.IndexOf(buffer, (byte)0);
            int count = end >= 0 ? end : buffer.Length;
            return Encoding.GetEncoding(1252).GetString(buffer, 0, count);
        }

        private static string NormalizeNumpadPassword(string raw)
        {
            if (string.IsNullOrEmpty(raw))
                return string.Empty;

            var sb = new StringBuilder(raw.Length);
            foreach (var c in raw)
            {
                switch (c)
                {
                    case '-': sb.Append('0'); break;
                    case '#': sb.Append('1'); break;
                    case '(': sb.Append('2'); break;
                    case '"': sb.Append('3'); break;
                    case '%': sb.Append('4'); break;
                    case '\f': sb.Append('5'); break;
                    case '\'': sb.Append('6'); break;
                    case '$': sb.Append('7'); break;
                    case '&': sb.Append('8'); break;
                    case '!': sb.Append('9'); break;
                    default: sb.Append(c); break;
                }
            }
            return sb.ToString();
        }
    }
}