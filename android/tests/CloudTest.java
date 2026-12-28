package com.banyi.reader;

import java.io.File;
import java.io.IOException;
import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.time.Clock;
import java.time.Instant;
import java.time.ZoneOffset;
import java.util.Arrays;
import java.util.concurrent.CountDownLatch;
import java.util.concurrent.FutureTask;
import java.util.concurrent.TimeUnit;
import java.util.concurrent.atomic.AtomicBoolean;

/** JVM-only test with a fixed transport, a temporary folder, and no account or socket. */
public final class CloudTest {
    private static final String KEY = "synthetic-only-for-tests";
    private static final String SOURCE = "Could you send the file tomorrow?";
    private static final Instant WHEN = Instant.parse("2026-12-28T02:00:00Z");
    private static final Clock CLOCK = Clock.fixed(WHEN, ZoneOffset.UTC);

    private static final class Fake implements Cloud.Transport {
        int calls, code = 200;
        String reason = "stop", model;
        long created;
        boolean usage = true, timeout;
        CountDownLatch started, release;
        @Override public Cloud.Reply post(String id, String key, String source, int maxTokens) throws IOException {
            calls++;
            model = id;
            if (!key.equals(KEY) || !source.equals(SOURCE) || maxTokens != 192) throw new AssertionError("request");
            if (started != null) {
                started.countDown();
                try {
                    if (!release.await(5, TimeUnit.SECONDS)) throw new AssertionError("UI blocked");
                } catch (InterruptedException ex) { throw new AssertionError(ex); }
            }
            if (timeout) throw new IOException("模拟超时");
            Cloud.Reply reply = new Cloud.Reply(code);
            reply.reason = reason;
            reply.text = "你明天能把文件发过来吗？";
            reply.created = created;
            if (usage) reply.tokens(250, 100, 150, 50);
            return reply;
        }
    }

    private static void check(boolean passed, String label) {
        if (!passed) throw new AssertionError(label);
        System.out.println("PASS " + label);
    }

    private static void reject(Cloud cloud, int engine, String key, double budget, String text,
                               AtomicBoolean cancel, String message) {
        try {
            cloud.translate(engine, key, budget, text, cancel);
            throw new AssertionError("Expected " + message);
        } catch (IOException expected) {
            if (!expected.getMessage().contains(message)) throw new AssertionError(expected);
        }
    }

    public static void main(String[] args) throws Exception {
        File dir = Files.createTempDirectory("banyi-ledger-").toFile();
        File file = new File(dir, "deepseek-usage.bin");
        try {
            Fake fake = new Fake();
            Cloud cloud = new Cloud(dir, fake, CLOCK);
            AtomicBoolean stop = new AtomicBoolean();
            reject(cloud, 1, KEY, 1, SOURCE, stop, "请选择");
            reject(cloud, 3, "", 1, SOURCE, stop, "API Key");
            reject(cloud, 4, KEY, Double.NaN, SOURCE, stop, "预算");
            reject(cloud, 3, KEY, 1.002, SOURCE, stop, "预算");
            reject(cloud, 3, KEY, 1, "Login code 63030", stop, "跳过");
            reject(cloud, 3, KEY, 1, "sk-syntheticvalue123456", stop, "跳过");
            reject(cloud, 3, KEY, 1, SOURCE, new AtomicBoolean(true), "取消");
            char[] chars = new char[12001];
            Arrays.fill(chars, 'x');
            reject(cloud, 3, KEY, 1, new String(chars), stop, "12000");
            reject(cloud, 4, KEY, 0.01, new String(chars, 0, 1000), stop, "预算不足");
            check(fake.calls == 0 && "¥0.00".equals(cloud.today()), "invalid, sensitive, over-budget and cancelled messages stay offline");

            check(Cloud.peak(WHEN.toEpochMilli()) && !Cloud.peak(WHEN.minusSeconds(7200).toEpochMilli()) &&
                  !Cloud.peak(WHEN.plusSeconds(7200).toEpochMilli()) && Cloud.peak(WHEN.plusSeconds(14400).toEpochMilli()) &&
                  !Cloud.peak(WHEN.plusSeconds(28800).toEpochMilli()) && !Cloud.peak(WHEN.minusSeconds(172800).toEpochMilli()) &&
                  !Cloud.peak(WHEN.plusSeconds(345600).toEpochMilli()), "China peak, weekend, off-peak and holiday boundaries");
            check(Cloud.price(3, false, 100, 150, 50) == 35200 && Cloud.price(4, false, 100, 150, 50) == 136500,
                "off-peak rates match Windows");
            Cloud.Reply reply = new Cloud.Reply(200);
            reply.tokens(250, -1, 150, 50);
            check(reply.usage && reply.hit == 100 && reply.miss == 150, "missing cache hit fallback");
            reply.tokens(250, 120, 150, 50);
            check(!reply.usage, "inconsistent token totals rejected");

            String output = cloud.translate(3, KEY, 1, SOURCE, stop);
            check(output.contains("明天") && fake.model.equals("deepseek-flash") && "¥0.000704".equals(cloud.today()),
                "Flash result and actual usage");
            fake.reason = "length";
            reject(cloud, 4, KEY, 1, SOURCE, stop, "过长");
            check(fake.model.equals("deepseek-v4-pro") && "¥0.003434".equals(cloud.today()) &&
                cloud.summary().contains("Pro 高峰 300 Token，约 ¥0.00273"), "truncated Pro still charged from usage");
            String disk = new String(Files.readAllBytes(file.toPath()), StandardCharsets.UTF_8);
            check(!disk.contains(KEY) && !disk.contains(SOURCE) && !disk.contains(output), "no plaintext credentials or messages in ledger");
            fake.reason = "stop";
            for (int status : new int[]{401, 402, 429}) {
                fake.code = status;
                reject(cloud, 3, KEY, 1, SOURCE, stop, status == 401 ? "密钥" : status == 402 ? "余额" : "过多");
            }
            check(fake.calls == 5 && cloud.summary().contains("0 笔待核对，今日预留 ¥0.00") &&
                "¥0.003434".equals(cloud.today()), "rejections release holds without retry");
            fake.code = 200;
            fake.started = new CountDownLatch(1);
            fake.release = new CountDownLatch(1);
            FutureTask<String> pending = new FutureTask<>(() -> {
                reject(cloud, 3, KEY, 1, SOURCE, stop, "取消");
                return cloud.today();
            });
            new Thread(pending).start();
            check(fake.started.await(5, TimeUnit.SECONDS) && cloud.summary().contains("1 笔处理中") &&
                  new Cloud(dir, fake, CLOCK).summary().contains("1 笔待核对"), "UI reads during network I/O and pre-dispatch hold survives restart");
            stop.set(true);
            fake.release.countDown();
            check("¥0.004138".equals(pending.get(5, TimeUnit.SECONDS)), "late usage after a switch is accounted for");
            stop.set(false);
            fake.started = null;
            fake.usage = false;
            cloud.translate(3, KEY, 1, SOURCE, stop);
            fake.code = 503;
            reject(cloud, 3, KEY, 1, SOURCE, stop, "不可用");
            fake.timeout = true;
            reject(cloud, 3, KEY, 1, SOURCE, stop, "模拟超时");
            Cloud reopened = new Cloud(dir, fake, CLOCK);
            check(reopened.summary().contains("3 笔待核对") && "¥0.004138".equals(reopened.today()),
                "missing usage, server errors and timeouts preserve holds without inventing costs");
            reject(reopened, 3, KEY, .01, SOURCE, stop, "预算不足");
            Clock nextDay = Clock.fixed(WHEN.plusSeconds(14 * 3600), ZoneOffset.UTC);
            Cloud rolled = new Cloud(dir, fake, nextDay);
            check("¥0.00".equals(rolled.today()) && rolled.summary().contains("累计约 ¥0.004138"), "Beijing midnight and lifetime total");
            Files.write(file.toPath(), new byte[] {1, 2, 3});
            int count = fake.calls;
            reject(new Cloud(dir, fake, CLOCK), 3, KEY, 1, SOURCE, stop, "费用记录不可用");
            check(fake.calls == count, "damaged records block paid requests");
        } finally {
            Files.deleteIfExists(file.toPath());
            Files.deleteIfExists(new File(dir, "deepseek-usage.bin.new").toPath());
            Files.deleteIfExists(dir.toPath());
        }
    }
}
