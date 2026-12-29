using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Net;
using System.Text;

namespace Tesserafin.Networking.LocalName;

/// <summary>
/// The few messages of multicast DNS (RFC 6762) that a machine with one name and one address needs.
/// </summary>
internal static class LocalNameMessage
{
    private const int HeaderLength = 12;
    private const ushort Response = 0x8400;
    private const ushort Internet = 1;

    /// <summary>The highest bit of a class: a unicast answer is wanted, or the answer replaces those that are known.</summary>
    private const ushort ClassFlag = 0x8000;

    private const ushort TypeAddress = 1;
    private const ushort TypeNoOther = 47;
    private const ushort TypeAddressV6 = 28;
    private const ushort TypeAny = 255;

    /// <summary>
    /// Asks the network who has a name.
    /// </summary>
    /// <param name="name">The name, such as <c>tesserafin.local</c>.</param>
    /// <returns>The message.</returns>
    public static byte[] Ask(string name)
    {
        var writer = new Writer();
        writer.Header(0, 0, 1, 0, 0);
        writer.Question(name, TypeAny, Internet | ClassFlag);
        return writer.ToArray();
    }

    /// <summary>
    /// Says that a name has an address, and no other one.
    /// </summary>
    /// <param name="name">The name.</param>
    /// <param name="address">The IPv4 address.</param>
    /// <returns>The message, for the whole network.</returns>
    public static byte[] Answer(string name, IPAddress address)
    {
        var writer = new Writer();
        writer.Header(0, Response, 0, 1, 1);
        writer.Address(name, address, ClassFlag, 120);

        // Without this, a device that also looks for an IPv6 address waits for seconds before it opens the page.
        writer.OnlyAnAddress(name, ClassFlag, 120);
        return writer.ToArray();
    }

    /// <summary>
    /// Answers a program that speaks plain DNS: it expects its own question and number back.
    /// </summary>
    /// <param name="question">The question of the program.</param>
    /// <param name="name">The name that it asks for.</param>
    /// <param name="address">The IPv4 address.</param>
    /// <returns>The message, for this program only.</returns>
    public static byte[] AnswerPlain(Question question, string name, IPAddress address)
    {
        var writer = new Writer();
        var hasAddress = question.Type is TypeAddress or TypeAny;
        writer.Header(question.Id, Response, 1, hasAddress ? 1 : 0, 0);
        writer.Question(name, question.Type, Internet);
        if (hasAddress)
        {
            writer.Address(name, address, 0, 10);
        }

        return writer.ToArray();
    }

    /// <summary>
    /// Reads the address that a message gives to a name.
    /// </summary>
    /// <param name="message">The message, from anyone on the network.</param>
    /// <param name="name">The name.</param>
    /// <param name="address">The address.</param>
    /// <returns><c>true</c> when the message gives one.</returns>
    public static bool TryReadAddress(ReadOnlySpan<byte> message, string name, out IPAddress address)
    {
        address = IPAddress.None;
        if (message.Length < HeaderLength || !IsAnswer(message))
        {
            return false;
        }

        var offset = HeaderLength;
        for (var i = Count(message, 4); i > 0; i--)
        {
            if (!TryReadName(message, ref offset, out _))
            {
                return false;
            }

            offset += 4;
        }

        for (var i = Count(message, 6) + Count(message, 8) + Count(message, 10); i > 0; i--)
        {
            if (!TryReadName(message, ref offset, out var owner) || offset + 10 > message.Length)
            {
                return false;
            }

            var type = BinaryPrimitives.ReadUInt16BigEndian(message[offset..]);
            var length = BinaryPrimitives.ReadUInt16BigEndian(message[(offset + 8)..]);
            offset += 10;
            if (offset + length > message.Length)
            {
                return false;
            }

            if (type == TypeAddress && length == 4 && IsSame(owner, name))
            {
                address = new IPAddress(message.Slice(offset, length));
                return true;
            }

            offset += length;
        }

        return false;
    }

    /// <summary>
    /// Reads the question that a message asks about a name.
    /// </summary>
    /// <param name="message">The message, from anyone on the network.</param>
    /// <param name="name">The name.</param>
    /// <param name="question">The question.</param>
    /// <returns><c>true</c> when an answer is owed.</returns>
    public static bool TryReadQuestion(ReadOnlySpan<byte> message, string name, out Question question)
    {
        question = default;
        if (message.Length < HeaderLength || IsAnswer(message))
        {
            return false;
        }

        var offset = HeaderLength;
        for (var i = Count(message, 4); i > 0; i--)
        {
            if (!TryReadName(message, ref offset, out var asked) || offset + 4 > message.Length)
            {
                return false;
            }

            var type = BinaryPrimitives.ReadUInt16BigEndian(message[offset..]);
            var kind = BinaryPrimitives.ReadUInt16BigEndian(message[(offset + 2)..]) & ~ClassFlag;
            offset += 4;
            if (type is TypeAddress or TypeAddressV6 or TypeAny && kind is Internet or TypeAny && IsSame(asked, name))
            {
                question = new Question(BinaryPrimitives.ReadUInt16BigEndian(message), type);
                return true;
            }
        }

        return false;
    }

    private static bool IsAnswer(ReadOnlySpan<byte> message) => (message[2] & 0x80) != 0;

    private static int Count(ReadOnlySpan<byte> message, int offset) => BinaryPrimitives.ReadUInt16BigEndian(message[offset..]);

    private static bool IsSame(string left, string right) => string.Equals(left, right, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Reads a name, whose end may be written elsewhere in the message. Every jump goes back, so that a message
    /// made to turn in circles ends.
    /// </summary>
    private static bool TryReadName(ReadOnlySpan<byte> message, ref int offset, out string name)
    {
        var text = new StringBuilder();
        name = string.Empty;
        var position = offset;
        var limit = message.Length;
        var hasJumped = false;
        while (position < limit)
        {
            int length = message[position++];
            if (length == 0)
            {
                offset = hasJumped ? offset : position;
                name = text.ToString();
                return true;
            }

            if ((length & 0xC0) == 0xC0)
            {
                if (position >= message.Length)
                {
                    return false;
                }

                var target = ((length & 0x3F) << 8) | message[position++];
                offset = hasJumped ? offset : position;
                hasJumped = true;
                limit = Math.Min(limit, position - 2);
                position = target;
                continue;
            }

            if (length > 63 || position + length > limit || text.Length + length > 255)
            {
                return false;
            }

            text.Append(text.Length == 0 ? string.Empty : ".").Append(Encoding.UTF8.GetString(message.Slice(position, length)));
            position += length;
        }

        return false;
    }

    /// <summary>
    /// A question about the name.
    /// </summary>
    /// <param name="Id">Its number, which a plain answer repeats.</param>
    /// <param name="Type">The kind of address that is wanted.</param>
    internal readonly record struct Question(ushort Id, ushort Type);

    private sealed class Writer
    {
        private readonly List<byte> _bytes = [];

        public byte[] ToArray() => _bytes.ToArray();

        public void Header(ushort id, ushort flags, ushort questions, int answers, ushort others)
        {
            Number(id);
            Number(flags);
            Number(questions);
            Number((ushort)answers);
            Number(0);
            Number(others);
        }

        public void Question(string name, ushort type, ushort kind)
        {
            Name(name);
            Number(type);
            Number(kind);
        }

        public void Address(string name, IPAddress address, ushort flag, ushort seconds)
            => Record(name, TypeAddress, flag, seconds, address.GetAddressBytes());

        public void OnlyAnAddress(string name, ushort flag, ushort seconds)
        {
            // The next name is the name itself, then one byte of types whose second bit is the IPv4 address.
            var data = new Writer();
            data.Name(name);
            data._bytes.AddRange([0, 1, 0x40]);
            Record(name, TypeNoOther, flag, seconds, data.ToArray());
        }

        private void Record(string name, ushort type, ushort flag, ushort seconds, byte[] data)
        {
            Question(name, type, (ushort)(Internet | flag));
            Number(0);
            Number(seconds);
            Number((ushort)data.Length);
            _bytes.AddRange(data);
        }

        private void Name(string name)
        {
            foreach (var label in name.Split('.'))
            {
                var bytes = Encoding.UTF8.GetBytes(label);
                _bytes.Add((byte)bytes.Length);
                _bytes.AddRange(bytes);
            }

            _bytes.Add(0);
        }

        private void Number(ushort value)
        {
            _bytes.Add((byte)(value >> 8));
            _bytes.Add((byte)value);
        }
    }
}
