const fieldKeyPattern = /^[A-Za-z][A-Za-z0-9_]*$/;

/** 與後端 Field Key 規則相同：英文字母開頭，其後為英數或底線，最長 100。 */
export function isFieldKey(value) {
  return typeof value === 'string' && value.length <= 100 && fieldKeyPattern.test(value);
}

/**
 * 產生 Table 內唯一的 Field Key。
 * GUID 可能以數字開頭，不能直接當 Key，所以固定加字母前綴。
 */
export function allocateFieldKey(taken, createId = () => crypto.randomUUID()) {
  const used = new Set(taken);
  for (let attempt = 0; attempt < 8; attempt += 1) {
    const key = `f${String(createId()).replaceAll('-', '')}`;
    if (!used.has(key) && isFieldKey(key)) return key;
  }
  throw new Error('Could not allocate a field key.');
}
