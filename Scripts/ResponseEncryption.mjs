import assert from 'node:assert/strict';

export async function createTab() {
  const pair = await crypto.subtle.generateKey({
    name: 'RSA-OAEP', modulusLength: 2048, publicExponent: new Uint8Array([1, 0, 1]), hash: 'SHA-256'
  }, false, ['encrypt', 'decrypt']);
  const header = Buffer.from(await crypto.subtle.exportKey('spki', pair.publicKey)).toString('base64url');
  async function open(envelope) {
    assert.deepEqual(Object.keys(envelope), ['data']);
    const parts = envelope.data.split('.');
    assert.equal(parts.length, 5);
    const [protectedHeader, wrapped, iv, ciphertext, tag] = parts.map(s => Buffer.from(s, 'base64url'));
    assert.deepEqual(JSON.parse(protectedHeader), { alg: 'RSA-OAEP-256', enc: 'A256GCM', cty: 'application/json' });
    assert.equal(iv.length, 12);
    assert.equal(tag.length, 16);
    const raw = await crypto.subtle.decrypt({ name: 'RSA-OAEP' }, pair.privateKey, wrapped);
    const key = await crypto.subtle.importKey('raw', raw, 'AES-GCM', false, ['decrypt']);
    const plaintext = await crypto.subtle.decrypt({
      name: 'AES-GCM', iv, additionalData: Buffer.from(parts[0]), tagLength: 128
    }, key, Buffer.concat([ciphertext, tag]));
    return JSON.parse(new TextDecoder().decode(plaintext));
  }
  return { header, open };
}
