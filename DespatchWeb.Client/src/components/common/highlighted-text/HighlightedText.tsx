import {Fragment} from 'react';

interface HighlightedTextProps {
    text: string;
    term?: string;
}

const escapeRegex = (value: string) => value.replace(/[.*+?^${}()|[\]\\]/g, '\\$&');

export function HighlightedText({text, term}: HighlightedTextProps) {
    if (!term || !text) return <>{text}</>;

    const parts = text.split(new RegExp(`(${escapeRegex(term)})`, 'gi'));
    return (
        <>
            {parts.map((part, i) => (
                // split() with one capture group puts matches at odd indexes
                <Fragment key={i}>{i % 2 === 1 ? <mark>{part}</mark> : part}</Fragment>
            ))}
        </>
    );
}
