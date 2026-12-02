import http from 'k6/http';
import { check, sleep } from 'k6';
import { Counter, Rate } from 'k6/metrics';

const BASE_URL = __ENV.BASE_URL || 'http://localhost:8090';

const transferSuccessCount = new Counter('transfer_success_count');
const rateLimitedCount = new Counter('rate_limited_429_count');
const unexpectedErrorRate = new Rate('unexpected_error_rate');

export const options = {
    scenarios: {
        concurrent_transfers: {
            executor: 'ramping-vus',
            startVUs: 10,
            stages: [
                { duration: '10s', target: 40 },  // 40 eşzamanlı kullanıcıya ısınma
                { duration: '25s', target: 100 }, // Max Pool Size (100) ile birebir zirve yük
                { duration: '10s', target: 0 },   // Kademeli soğuma
            ],
            gracefulRampDown: '10s',
        },
    },
    thresholds: {
        http_req_duration: ['p(95)<1500'],    // 100 paralel hot-account kilidi altında %95 < 1.5s
        unexpected_error_rate: ['rate<0.01'], // Beklenmeyen hata oranı %1'in altında kalmalı
    },
};

const jsonHeaders = {
    headers: { 'Content-Type': 'application/json' },
};

function generateValidTckn() {
    const digits = [Math.floor(Math.random() * 9) + 1];
    for (let i = 1; i < 9; i++) {
        digits.push(Math.floor(Math.random() * 10));
    }
    const oddSum = digits[0] + digits[2] + digits[4] + digits[6] + digits[8];
    const evenSum = digits[1] + digits[3] + digits[5] + digits[7];
    const d10 = ((oddSum * 7 - evenSum) % 10 + 10) % 10;
    digits.push(d10);
    const d11 = digits.reduce((acc, v) => acc + v, 0) % 10;
    digits.push(d11);
    return digits.join('');
}

function extractData(res) {
    try {
        const body = res.json();
        return body?.data !== undefined ? body.data : body;
    } catch {
        return null;
    }
}

export function setup() {
    const uniqueSuffix = Date.now();
    const password = 'Password123!';

    const userA = {
        fullName: 'LoadTest UserA',
        email: `load.user.a.${uniqueSuffix}@fintransfer.local`,
        identityNumber: generateValidTckn(),
        password: password,
    };

    let tcknB = generateValidTckn();
    while (tcknB === userA.identityNumber) {
        tcknB = generateValidTckn();
    }

    const userB = {
        fullName: 'LoadTest UserB',
        email: `load.user.b.${uniqueSuffix}@fintransfer.local`,
        identityNumber: tcknB,
        password: password,
    };

    // 1. Müşterileri oluştur
    const createARes = http.post(`${BASE_URL}/api/Customers`, JSON.stringify(userA), jsonHeaders);
    const createBRes = http.post(`${BASE_URL}/api/Customers`, JSON.stringify(userB), jsonHeaders);

    check(createARes, { 'User A olusturuldu': (r) => r.status === 200 || r.status === 201 });
    check(createBRes, { 'User B olusturuldu': (r) => r.status === 200 || r.status === 201 });

    const customerAId = extractData(createARes)?.id || extractData(createARes)?.customerId || extractData(createARes);
    const customerBId = extractData(createBRes)?.id || extractData(createBRes)?.customerId || extractData(createBRes);

    // 2. User A ile giriş yap, hesap aç ve 1.000.000 TRY yatır
    const jarA = new http.CookieJar();
    const loginARes = http.post(
        `${BASE_URL}/api/Auth/login`,
        JSON.stringify({ email: userA.email, password: userA.password }),
        { headers: { 'Content-Type': 'application/json' }, jar: jarA }
    );
    check(loginARes, { 'User A login basarili': (r) => r.status === 200 });

    const accARes = http.post(
        `${BASE_URL}/api/Accounts`,
        JSON.stringify({ customerId: customerAId, accountName: 'K6 Hesap A', currency: 'TRY' }),
        { headers: { 'Content-Type': 'application/json' }, jar: jarA }
    );
    const accountAId = extractData(accARes)?.id || extractData(accARes)?.accountId || extractData(accARes);

    const initialDeposit = 1000000;
    const depARes = http.post(
        `${BASE_URL}/api/Transactions/deposit`,
        JSON.stringify({ accountId: accountAId, amount: initialDeposit, description: 'K6 Baslangic Bakiye A' }),
        { headers: { 'Content-Type': 'application/json' }, jar: jarA }
    );
    check(depARes, { 'User A ilk bakiye yatirildi': (r) => r.status === 200 });

    // 3. User B ile giriş yap, hesap aç ve 1.000.000 TRY yatır
    const jarB = new http.CookieJar();
    const loginBRes = http.post(
        `${BASE_URL}/api/Auth/login`,
        JSON.stringify({ email: userB.email, password: userB.password }),
        { headers: { 'Content-Type': 'application/json' }, jar: jarB }
    );
    check(loginBRes, { 'User B login basarili': (r) => r.status === 200 });

    const accBRes = http.post(
        `${BASE_URL}/api/Accounts`,
        JSON.stringify({ customerId: customerBId, accountName: 'K6 Hesap B', currency: 'TRY' }),
        { headers: { 'Content-Type': 'application/json' }, jar: jarB }
    );
    const accountBId = extractData(accBRes)?.id || extractData(accBRes)?.accountId || extractData(accBRes);

    const depBRes = http.post(
        `${BASE_URL}/api/Transactions/deposit`,
        JSON.stringify({ accountId: accountBId, amount: initialDeposit, description: 'K6 Baslangic Bakiye B' }),
        { headers: { 'Content-Type': 'application/json' }, jar: jarB }
    );
    check(depBRes, { 'User B ilk bakiye yatirildi': (r) => r.status === 200 });

    return {
        userA,
        userB,
        accountAId,
        accountBId,
        expectedTotalBalance: initialDeposit * 2, // 2.000.000 TRY
    };
}

export default function (data) {
    const isUserA = __VU % 2 === 1;
    const currentUser = isUserA ? data.userA : data.userB;
    const sourceAccountId = isUserA ? data.accountAId : data.accountBId;
    const targetAccountId = isUserA ? data.accountBId : data.accountAId;

    const jar = http.cookieJar();
    const cookies = jar.cookiesForURL(BASE_URL);
    if (!cookies || Object.keys(cookies).length === 0) {
        const loginRes = http.post(
            `${BASE_URL}/api/Auth/login`,
            JSON.stringify({ email: currentUser.email, password: currentUser.password }),
            jsonHeaders
        );

        if (loginRes.status === 429) {
            rateLimitedCount.add(1);
            sleep(1);
            return;
        }

        if (loginRes.status !== 200) {
            unexpectedErrorRate.add(1);
            return;
        }
    }

    // 1. Eşzamanlı Karşılıklı Transfer
    const transferPayload = JSON.stringify({
        sourceAccountId: sourceAccountId,
        targetAccountId: targetAccountId,
        amount: 10,
        description: `K6-500VU VU-${__VU} Iter-${__ITER}`,
    });

    const transferRes = http.post(`${BASE_URL}/api/Transactions/transfer`, transferPayload, jsonHeaders);

    if (transferRes.status === 200) {
        transferSuccessCount.add(1);
        unexpectedErrorRate.add(0);
    } else if (transferRes.status === 429) {
        rateLimitedCount.add(1);
        unexpectedErrorRate.add(0);
    } else {
        unexpectedErrorRate.add(1);
        if (__ITER < 3) {
            console.error(`Transfer Hatasi [${transferRes.status}]: ${transferRes.body}`);
        }
    }

    // 2. Hesap Detayı, Ledger ve Özet Rapor Okuma İstekleri
    const accRes = http.get(`${BASE_URL}/api/Accounts/${sourceAccountId}`);
    const ledgerRes = http.get(`${BASE_URL}/api/Accounts/${sourceAccountId}/ledger?pageNumber=1&pageSize=10`);
    const summaryRes = http.get(`${BASE_URL}/api/Reports/accounts/${sourceAccountId}/summary`);

    [accRes, ledgerRes, summaryRes].forEach((res) => {
        if (res.status === 429) {
            rateLimitedCount.add(1);
            unexpectedErrorRate.add(0);
        } else if (res.status !== 200) {
            unexpectedErrorRate.add(1);
        } else {
            unexpectedErrorRate.add(0);
        }
    });

    sleep(0.5);
}

export function teardown(data) {
    const jarA = new http.CookieJar();
    http.post(
        `${BASE_URL}/api/Auth/login`,
        JSON.stringify({ email: data.userA.email, password: data.userA.password }),
        { headers: { 'Content-Type': 'application/json' }, jar: jarA }
    );
    const accARes = http.get(`${BASE_URL}/api/Accounts/${data.accountAId}`, { jar: jarA });
    const balanceA = Number(extractData(accARes)?.balance ?? 0);

    const jarB = new http.CookieJar();
    http.post(
        `${BASE_URL}/api/Auth/login`,
        JSON.stringify({ email: data.userB.email, password: data.userB.password }),
        { headers: { 'Content-Type': 'application/json' }, jar: jarB }
    );
    const accBRes = http.get(`${BASE_URL}/api/Accounts/${data.accountBId}`, { jar: jarB });
    const balanceB = Number(extractData(accBRes)?.balance ?? 0);

    const actualTotal = balanceA + balanceB;

    console.log('====================================================');
    console.log(`Hesap A Son Bakiye : ${balanceA} TRY`);
    console.log(`Hesap B Son Bakiye : ${balanceB} TRY`);
    console.log(`Beklenen Toplam    : ${data.expectedTotalBalance} TRY`);
    console.log(`Gerceklesen Toplam : ${actualTotal} TRY`);
    console.log('====================================================');

    check(actualTotal, {
        'PARA KAYBI YOK: Toplam bakiye kurusu kurusuna esit': (total) => total === data.expectedTotalBalance,
    });
}