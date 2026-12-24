export const MAX_CUSTOM_CHARGE_DESCRIPTION = 100;

export interface CustomChargeDraft {
    description: string;
    amount: string;
}

export const parseChargeAmount = (value: string): number => {
    const n = Number(value.replace(/[$,\s]/g, ''));
    return Number.isFinite(n) ? Math.round(n * 100) / 100 : 0;
};

export function customChargeProblem(draft: CustomChargeDraft): string | null {
    if (!draft.description.trim()) return 'Enter a description.';
    if (draft.description.trim().length > MAX_CUSTOM_CHARGE_DESCRIPTION) return `The description can be at most ${MAX_CUSTOM_CHARGE_DESCRIPTION} characters.`;
    if (/fuel/i.test(draft.description)) return "The description can't contain the word Fuel (it would be counted as fuel).";
    if (parseChargeAmount(draft.amount) === 0) return 'Enter an amount. A negative amount is a discount.';
    return null;
}
