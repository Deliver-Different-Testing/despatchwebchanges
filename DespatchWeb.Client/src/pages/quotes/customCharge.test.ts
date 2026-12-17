import {describe, expect, it} from 'vitest';
import {customChargeProblem, parseChargeAmount} from './customCharge';

describe('custom charge drafts', () => {
    it('reads an amount with a symbol, commas or a minus', () => {
        expect(parseChargeAmount('$1,200.5')).toBe(1200.5);
        expect(parseChargeAmount('-25')).toBe(-25);
        expect(parseChargeAmount('abc')).toBe(0);
    });

    it('needs a description and a non-zero amount', () => {
        expect(customChargeProblem({description: 'Third man', amount: '200'})).toBeNull();
        expect(customChargeProblem({description: 'Discount', amount: '-20'})).toBeNull();
        expect(customChargeProblem({description: '', amount: '200'})).not.toBeNull();
        expect(customChargeProblem({description: 'Third man', amount: '0'})).not.toBeNull();
        expect(customChargeProblem({description: 'x'.repeat(101), amount: '5'})).not.toBeNull();
        expect(customChargeProblem({description: 'Fuel call-out', amount: '5'})).not.toBeNull();
    });
});
