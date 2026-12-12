import Checkbox from "@mui/material/Checkbox";
import FormControlLabel from "@mui/material/FormControlLabel";
import Link from "@mui/material/Link";
import Paper from "@mui/material/Paper";
import Stack from "@mui/material/Stack";
import Typography from "@mui/material/Typography";
import type { TrainingDocument } from "../core/progress";
import type { Book } from "../core/syllabus";

/** Whether he has the book: an order record in the syllabus, or his tick. */
export const hasBook = (book: Book, document: TrainingDocument): boolean =>
  !!book.owned || book.id in document.library;

/**
 * The books the syllabus reads, in the order they are first used: what each
 * is for, why it was picked, its price where it was seen, and a legal free
 * copy where one exists. The owner ticks what he has.
 */
export default function BooksView({
  books,
  owner,
  document,
  change,
}: {
  books: Book[];
  owner: boolean;
  document: TrainingDocument;
  change: (fn: (current: TrainingDocument) => TrainingDocument) => void;
}) {
  const missing = books.filter(
    (book) => !hasBook(book, document) && !book.free,
  );
  const toggle = (book: Book, on: boolean) =>
    change((current) => {
      const library = { ...current.library };
      if (on) library[book.id] = new Date().toISOString();
      else delete library[book.id];
      return { ...current, library };
    });
  return (
    <Stack spacing={2.5} component="section" aria-label="Books">
      <Typography variant="body2">
        {books.length} books. {books.filter((book) => book.free).length} have a
        free copy from the author or publisher.
        {owner
          ? ` ${missing.length} to buy that have no free copy.`
          : ""}
      </Typography>
      <Stack component="ul" spacing={1.5} sx={{ p: 0, m: 0 }}>
        {books.map((book) => (
          <Paper
            key={book.id}
            variant="outlined"
            component="li"
            sx={{ p: 2, listStyle: "none" }}
          >
            <Stack spacing={0.75}>
              <Typography
                variant="subtitle1"
                component="h3"
                sx={{ fontWeight: 600 }}
              >
                {book.title}
                {book.edition ? `, ${book.edition}` : ""}
              </Typography>
              <Typography variant="body2" sx={{ color: "text.secondary" }}>
                {book.author}. {book.role}
              </Typography>
              <Typography variant="body2">
                {book.free && (
                  <>
                    <Link href={book.free} target="_blank" rel="noopener">
                      Free copy
                    </Link>
                    {book.buy ? ". " : ""}
                  </>
                )}
                {book.buy && (
                  <>
                    <Link href={book.buy.url} target="_blank" rel="noopener">
                      Buy
                    </Link>
                    : {book.buy.price}, seen {book.buy.seen}
                  </>
                )}
              </Typography>
              <Typography variant="caption" sx={{ color: "text.secondary" }}>
                Why:{" "}
                {book.evidence.map((source, index) => (
                  <span key={source.url}>
                    {index > 0 ? "; " : ""}
                    <Link href={source.url} target="_blank" rel="noopener">
                      {source.label}
                    </Link>
                  </span>
                ))}
                .
              </Typography>
              {book.owned ? (
                <Typography variant="body2">Owned: {book.owned}.</Typography>
              ) : (
                owner && (
                  <FormControlLabel
                    control={
                      <Checkbox
                        checked={book.id in document.library}
                        onChange={(event) => toggle(book, event.target.checked)}
                      />
                    }
                    label="I have it"
                  />
                )
              )}
            </Stack>
          </Paper>
        ))}
      </Stack>
    </Stack>
  );
}
