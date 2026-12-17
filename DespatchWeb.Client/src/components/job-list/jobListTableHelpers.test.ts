import {createMockDispatchJob} from '../../test/utils/mockData';
import {getRowVariant} from './jobListTableHelpers';
import {isSpeedColour, speedColourStyle} from './speedColours';

describe('getRowVariant with a speed colour', () => {
    const plain = createMockDispatchJob({direct: false, vehicle: {id: 1, text: 'Van'}, parentId: undefined});

    it('uses the speed variant for a plain job on a coloured speed', () => {
        expect(getRowVariant(plain, false, false, 'teal')).toBe('speed');
    });

    it('keeps selected, related, direct and chilled above the speed colour', () => {
        expect(getRowVariant(plain, true, false, 'teal')).toBe('selected');
        expect(getRowVariant(plain, false, true, 'teal')).toBe('related');
        expect(getRowVariant({...plain, direct: true}, false, false, 'teal')).toBe('direct');
        expect(getRowVariant({...plain, vehicle: {id: 2, text: 'Chilled van'}}, false, false, 'teal')).toBe('chilled');
        expect(getRowVariant({...plain, direct: true, vehicle: {id: 3, text: 'Frozen van'}}, false, false, 'teal')).toBe('direct-chilled');
    });

    it('puts the speed colour above multipart and child rows', () => {
        const child = {...plain, isParentOrSingle: false, parentId: 9};
        expect(getRowVariant(child, false, false, 'teal')).toBe('speed');
        expect(getRowVariant(child, false, false, undefined)).toBe('child');
    });

    it('ignores a missing or unknown colour', () => {
        expect(getRowVariant(plain, false, false, undefined)).toBeUndefined();
        expect(getRowVariant(plain, false, false, 'mauve')).toBeUndefined();
    });
});

describe('speedColours', () => {
    it('only accepts the Mantine names a tenant can pick', () => {
        expect(isSpeedColour('grape')).toBe(true);
        expect(isSpeedColour('#ff0000')).toBe(false);
        expect(isSpeedColour(undefined)).toBe(false);
    });

    it('builds row custom properties from the colour name, and nothing for an unknown one', () => {
        expect(speedColourStyle('teal')).toMatchObject({
            '--speed-bg': 'var(--mantine-color-teal-light)',
            '--speed-border': 'var(--mantine-color-teal-5)',
        });
        expect(speedColourStyle('red); x')).toBeUndefined();
    });
});
