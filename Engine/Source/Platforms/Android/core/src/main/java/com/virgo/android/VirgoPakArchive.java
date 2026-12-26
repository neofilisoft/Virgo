package com.virgo.android;

import java.io.IOException;
import java.nio.ByteBuffer;
import java.nio.ByteOrder;
import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.nio.file.Path;
import java.security.MessageDigest;
import java.security.NoSuchAlgorithmException;
import java.util.Collections;
import java.util.LinkedHashMap;
import java.util.Map;

/**
 * Pure Java 25 reader and SHA-256 verifier for Virgo VGPK (.pak / .vgpk) base & DLC archives.
 */
public final class VirgoPakArchive {
    private static final byte[] MAGIC = "VGPK".getBytes(StandardCharsets.US_ASCII);
    private static final int SUPPORTED_VERSION = 1;
    private static final String DEFAULT_PASSPHRASE = "VirgoResourceKey";

    public record Entry(String relativePath, long offset, int length, String sha256Hex) {}

    private final byte[] rawBytes;
    private final byte[] key;
    private final Map<String, Entry> entries;

    private VirgoPakArchive(byte[] rawBytes, byte[] key, Map<String, Entry> entries) {
        this.rawBytes = rawBytes;
        this.key = key;
        this.entries = Collections.unmodifiableMap(entries);
    }

    public static VirgoPakArchive open(Path pakPath) throws IOException {
        return open(pakPath, DEFAULT_PASSPHRASE);
    }

    public static VirgoPakArchive open(Path pakPath, String passphrase) throws IOException {
        byte[] all = Files.readAllBytes(pakPath);
        if (all.length < 16) {
            throw new IOException("Invalid VGPK archive (too small): " + pakPath);
        }
        for (int i = 0; i < 4; i++) {
            if (all[i] != MAGIC[i]) {
                throw new IOException("Invalid VGPK magic header: " + pakPath);
            }
        }

        ByteBuffer buf = ByteBuffer.wrap(all).order(ByteOrder.LITTLE_ENDIAN);
        int version = buf.getInt(4);
        if (version != SUPPORTED_VERSION) {
            throw new IOException("Unsupported VGPK version: " + version);
        }
        int count = buf.getInt(8);
        int tocOffset = buf.getInt(12);
        if (tocOffset < 16 || tocOffset >= all.length) {
            throw new IOException("Invalid VGPK table-of-contents offset: " + tocOffset);
        }

        buf.position(tocOffset);
        Map<String, Entry> parsed = new LinkedHashMap<>(count);
        for (int i = 0; i < count; i++) {
            int pathLen = buf.getInt();
            byte[] pathBytes = new byte[pathLen];
            buf.get(pathBytes);
            String relPath = new String(pathBytes, StandardCharsets.UTF_8);

            long offset = buf.getLong();
            int length = buf.getInt();
            int shaLen = buf.getInt();
            byte[] shaBytes = new byte[shaLen];
            buf.get(shaBytes);
            String sha = new String(shaBytes, StandardCharsets.US_ASCII);

            parsed.put(relPath, new Entry(relPath, offset, length, sha));
        }

        byte[] derivedKey = sha256(
            (passphrase == null || passphrase.isBlank() ? DEFAULT_PASSPHRASE : passphrase)
                .getBytes(StandardCharsets.UTF_8)
        );
        return new VirgoPakArchive(all, derivedKey, parsed);
    }

    public Map<String, Entry> entries() {
        return entries;
    }

    public byte[] readBytes(String relativePath, boolean verifySha256) throws IOException {
        String normalized = relativePath.replace('\\', '/');
        Entry entry = entries.get(normalized);
        if (entry == null) {
            throw new IOException("Resource not found in VGPK archive: " + normalized);
        }

        int off = Math.toIntExact(entry.offset());
        byte[] saltHash = sha256(entry.relativePath().getBytes(StandardCharsets.UTF_8));
        byte[] plain = new byte[entry.length()];
        for (int i = 0; i < entry.length(); i++) {
            plain[i] = (byte) (rawBytes[off + i] ^ key[i % key.length] ^ saltHash[i % saltHash.length]);
        }

        if (verifySha256) {
            String actualHex = toHexUpper(sha256(plain));
            if (!actualHex.equalsIgnoreCase(entry.sha256Hex())) {
                throw new IOException("SHA-256 verification failed for archive entry: " + normalized);
            }
        }
        return plain;
    }

    public int verifyAll() throws IOException {
        int count = 0;
        for (String path : entries.keySet()) {
            readBytes(path, true);
            count++;
        }
        return count;
    }

    private static byte[] sha256(byte[] input) {
        try {
            return MessageDigest.getInstance("SHA-256").digest(input);
        } catch (NoSuchAlgorithmException ex) {
            throw new IllegalStateException("SHA-256 unavailable", ex);
        }
    }

    private static String toHexUpper(byte[] bytes) {
        StringBuilder sb = new StringBuilder(bytes.length * 2);
        for (byte b : bytes) {
            sb.append(Character.forDigit((b >>> 4) & 0xF, 16));
            sb.append(Character.forDigit(b & 0xF, 16));
        }
        return sb.toString().toUpperCase();
    }
}
