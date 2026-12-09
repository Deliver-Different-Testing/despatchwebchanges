import {screen} from '@testing-library/react';
import {renderWithMantine} from '../../../test/utils';
import {HighlightedText} from './HighlightedText';

const marks = () => Array.from(document.querySelectorAll('mark')).map(m => m.textContent);

describe('HighlightedText', () => {
    it('marks every case-insensitive match and keeps the original casing', () => {
        renderWithMantine(<HighlightedText text="Anna and anna" term="ANNA"/>);

        expect(marks()).toEqual(['Anna', 'anna']);
        expect(document.body).toHaveTextContent('Anna and anna');
    });

    it('renders plain text when the term is empty or absent from the text', () => {
        const {rerender} = renderWithMantine(<HighlightedText text="Anna" term=""/>);
        expect(marks()).toEqual([]);

        rerender(<HighlightedText text="Anna" term="zzz"/>);
        expect(marks()).toEqual([]);
        expect(screen.getByText('Anna')).toBeInTheDocument();
    });

    it('does not match inside HTML entities and treats regex characters literally', () => {
        renderWithMantine(<HighlightedText text={'Smith &amp; Sons (Ltd)'} term="amp"/>);
        expect(marks()).toEqual(['amp']);
        expect(document.body).toHaveTextContent('Smith &amp; Sons (Ltd)');
    });

    it('matches terms containing &, < and regex metacharacters without injecting markup', () => {
        renderWithMantine(<HighlightedText text="A&B <b>x</b> (Ltd)" term="&B <b>"/>);

        expect(marks()).toEqual(['&B <b>']);
        expect(document.querySelector('b')).toBeNull();
        renderWithMantine(<HighlightedText text="(Ltd)" term="("/>);
        expect(marks()).toContain('(');
    });
});
