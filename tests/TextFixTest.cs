// Checks TextFix against what it should give. Run with tests\test.ps1.
using System;

static class TextFixTest
{
    static int count, wrong;

    static void Check(string what, string got, string expected)
    {
        count++;
        if (got == expected) return;
        wrong++;
        Console.WriteLine("WRONG " + what + ": expected [" + expected + "] but got [" + got + "]");
    }

    static void Drop(string s, string expected) { Check("DropFillers [" + s + "]", TextFix.DropFillers(s), expected); }

    static void Fit(string s, string before, string after, string expected)
    {
        Check("Fit [" + s + "] between [" + before + "] and [" + after + "]", TextFix.Fit(s, before, after), expected);
    }

    static int Main()
    {
        // "Um" and "uh" at the start, in the middle and at the end
        Drop("Um, this is a test.", "This is a test.");
        Drop("Um uh, this is a test.", "This is a test.");
        Drop("I was um thinking.", "I was thinking.");
        Drop("I was, um, thinking.", "I was thinking.");
        Drop("I was, um thinking.", "I was, thinking.");
        Drop("I know, and then um.", "I know, and then.");
        Drop("Is that it, uh?", "Is that it?");
        Drop("That is it. Um, now the next one.", "That is it. Now the next one.");
        Drop("He said \"stop.\" Uh, then he left.", "He said \"stop.\" Then he left.");
        Drop("UHM, yes, ummm, erm, fine.", "Yes fine.");
        Drop("Um.", "");
        Drop("", "");

        // Real words stay
        Drop("The umbrella hummed all summer.", "The umbrella hummed all summer.");
        Drop("Uh-huh, drum and album.", "Uh-huh, drum and album.");
        Drop("Er is a word here.", "Er is a word here.");

        // Nothing to fit
        Fit("", "a", "b", "");
        Fit("   ", null, null, "");

        // The app does not tell what is around the cursor
        Fit(" The end. ", null, null, "The end. ");
        Fit("The end.", "word", null, "The end. ");
        Fit("The end.", null, "word", "The end. ");

        // Spaces
        Fit("The end.", "", "", "The end. ");
        Fit("The end.", "Hello.", "", " The end. ");
        Fit("The end.", "Hello. ", "", "The end. ");
        Fit("The end.", "Hello.\n", "\nMore", "The end. ");
        Fit("Hello", "(", ")", "Hello");
        Fit("The end.", "Hello. ", " More", "The end.");
        Fit("The end.", "Hello. ", "More", "The end. ");
        Fit("Sayso", "folder/", "", "Sayso ");

        // Capitals in the middle of a sentence
        Fit("The end.", "this is", "", " the end. ");
        Fit("The end.", "this is ", "", "the end. ");
        Fit("Don\u2019t stop.", "please ", "", "don\u2019t stop. ");
        Fit("London is big.", "I think ", "", "London is big. ");
        Fit("I agree.", "and ", "", "I agree. ");
        Fit("IT works.", "and ", "", "IT works. ");
        Fit("A test.", "just ", "", "a test. ");
        Fit("The end.", "Really? ", "", "The end. ");
        Fit("The end.", "one line\n", "", "The end. ");

        // The full stop goes when the sentence goes on
        Fit("The red one.", "I like ", " best", "the red one");
        Fit("The red one.", "I like ", "best", "the red one ");
        Fit("The red one...", "I like ", " best", "the red one...");
        Fit("The red one?", "I like ", " best", "the red one?");
        Fit("The red one.", "I like it. ", " Best", "The red one.");

        // Quotes
        Fit("The end.", "\"", "\"", "the end.");
        Fit("The end.", "He said \"", "\"", "the end.");
        Fit("The end.", "\u201c", "\u201d", "the end.");
        Fit("The end.", "He said \"stop.\"", "", " The end. ");

        Console.WriteLine(count - wrong + " of " + count + " checks passed.");
        return wrong == 0 ? 0 : 1;
    }
}
