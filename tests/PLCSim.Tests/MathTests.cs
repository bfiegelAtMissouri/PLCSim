// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using PLCSim.Core;
using PLCSim.Core.Data;
using PLCSim.Core.Ladder;

namespace PLCSim.Tests;

/// <summary>Compare, compute, advanced math, and trigonometry instructions, as 1756-RM003 describes them.</summary>
public class MathTests
{
    private static Controller Run(string rung, params (string Name, DataType Type)[] tags)
    {
        var controller = new Controller(ControllerModel.L16ER);
        foreach (var (name, type) in tags)
        {
            controller.Tags.Add(new Tag(name, type));
        }
        var program = new Core.Program("MainProgram");
        var routine = new Routine("MainRoutine");
        routine.Rungs.Add(Rung.Parse(rung));
        program.Routines.Add(routine);
        controller.Programs.Add(program);
        Assert.Empty(controller.Verify());
        controller.ApplyRungValues(program, routine.Rungs[0]);
        controller.GoToRun();
        controller.Scan();
        return controller;
    }

    private static List<string> VerifyErrors(string rung, params (string Name, DataType Type)[] tags)
    {
        var controller = new Controller(ControllerModel.L16ER);
        foreach (var (name, type) in tags)
        {
            controller.Tags.Add(new Tag(name, type));
        }
        var program = new Core.Program("MainProgram");
        var routine = new Routine("MainRoutine");
        routine.Rungs.Add(Rung.Parse(rung));
        program.Routines.Add(routine);
        controller.Programs.Add(program);
        return controller.Verify();
    }

    private static DataRef At(Controller controller, string operand) => Operand.Parse(operand).Resolve(null, controller.Tags);

    private static long Int(Controller controller, string operand) => At(controller, operand).GetInteger();

    private static float Real(Controller controller, string operand) => At(controller, operand).GetReal();

    private static bool Bool(Controller controller, string operand) => At(controller, operand).GetBool();

    private static readonly (string, DataType) N = ("N", AtomicType.Dint);
    private static readonly (string, DataType) R = ("R", AtomicType.Real);
    private static readonly (string, DataType) Out = ("Out", AtomicType.Bool);

    [Theory]
    [InlineData("EQU(A,B)", "EQ(A,B)")]
    [InlineData("NEQ(A,B)GRT(A,B)GEQ(A,B)LES(A,B)LEQ(A,B)", "NE(A,B)GT(A,B)GE(A,B)LT(A,B)LE(A,B)")]
    [InlineData("LIM(0,A,9)MOV(A,B)", "LIMIT(0,A,9)MOVE(A,B)")]
    [InlineData("SQR(A,B)XPY(A,B,C)ASN(A,B)ACS(A,B)ATN(A,B)", "SQRT(A,B)EXPT(A,B,C)ASIN(A,B)ACOS(A,B)ATAN(A,B)")]
    public void MnemonicsRenamedInVersion36AreReadUnderTheirNewNames(string old, string current) =>
        Assert.Equal(current + ";", Rung.Parse(old + ";").Text);

    [Theory]
    [InlineData("ADD(-1,1,N);", true)]
    [InlineData("ADD(5,6,N);", false)]
    [InlineData("SUB(18,25,N);", true)]
    [InlineData("SUB(25,18,N);", false)]
    [InlineData("MUL(-1,-1,N);", false)]
    public void AddAndSubtractSetTheCarryFlagOnACarryOrBorrow(string rung, bool carry) =>
        Assert.Equal(carry, Run(rung, N).Status.C);

    [Fact]
    public void RealAdditionDoesNotSetTheCarryFlag() => Assert.False(Run("ADD(-1.0,1,R);", R).Status.C);

    [Fact]
    public void IntegerDivideByZeroStoresSourceAWithAMinorFault()
    {
        var c = Run("DIV(7,0,N);", N);
        Assert.Equal(7, Int(c, "N"));
        Assert.True(c.Status.V);
        Assert.True(c.Status.MinorFault);
    }

    [Fact]
    public void RealDivideByZeroStoresInfinityInARealAndMinusOneInAnInteger()
    {
        var c = Run("DIV(7.0,0,R)DIV(7.0,0,N);", R, N);
        Assert.Equal(float.PositiveInfinity, Real(c, "R"));
        Assert.Equal(-1, Int(c, "N"));
        Assert.True(c.Status.V);
    }

    [Fact]
    public void DivideIntoARealKeepsTheFractionAndIntoAnIntegerTruncates()
    {
        var c = Run("DIV(5,2,R)DIV(5,2,N);", R, N);
        Assert.Equal(2.5f, Real(c, "R"));
        Assert.Equal(2, Int(c, "N"));
    }

    [Fact]
    public void ModuloKeepsTheSignOfSourceA()
    {
        var c = Run("MOD(-7,3,N)MOD(7.5,2,R);", N, R);
        Assert.Equal(-1, Int(c, "N"));
        Assert.Equal(1.5f, Real(c, "R"));
    }

    [Fact]
    public void ModuloByZeroStoresSourceAWithAMinorFault()
    {
        var c = Run("MOD(9,0,N);", N);
        Assert.Equal(9, Int(c, "N"));
        Assert.True(c.Status.MinorFault);
    }

    [Fact]
    public void SquareRootOfANegativeSourceUsesItsAbsoluteValue()
    {
        var c = Run("SQRT(-16,N);", N);
        Assert.Equal(4, Int(c, "N"));
        Assert.False(c.Status.V);
    }

    [Fact]
    public void SquareRootTruncatesAnIntegerSourceAndRoundsARealSourceIntoAnInteger()
    {
        var c = Run("SQRT(3,N)SQRT(3.0,M);", N, ("M", AtomicType.Dint));
        Assert.Equal(1, Int(c, "N"));
        Assert.Equal(2, Int(c, "M"));
    }

    [Fact]
    public void NegateAndAbsoluteValue()
    {
        var c = Run("NEG(5,N)ABS(-2.5,R);", N, R);
        Assert.Equal(-5, Int(c, "N"));
        Assert.Equal(2.5f, Real(c, "R"));
        Assert.False(c.Status.N);
    }

    [Fact]
    public void AbsoluteValueOfTheMostNegativeDintOverflows()
    {
        var c = Run("ABS(-2147483648,N);", N);
        Assert.Equal(int.MinValue, Int(c, "N"));
        Assert.True(c.Status.V);
    }

    [Fact]
    public void LogarithmsOfPositiveValues()
    {
        var c = Run("LOG(1000,R)LN(1,S);", R, ("S", AtomicType.Real));
        Assert.Equal(3f, Real(c, "R"), 5);
        Assert.Equal(0f, Real(c, "S"));
    }

    [Fact]
    public void LogarithmOfZeroStoresNegativeInfinityAndSetsTheOverflowStatus()
    {
        var c = Run("LN(0,R);", R);
        Assert.True(float.IsNegativeInfinity(Real(c, "R")));
        Assert.True(c.Status.V);
        Assert.True(c.Status.MinorFault);
    }

    [Fact]
    public void SineOfASourceBeyondTheTrigonometricLimitStoresInfinityAndSetsTheOverflowStatus()
    {
        var c = Run("SIN(300000.0,R);", R);
        Assert.True(float.IsPositiveInfinity(Real(c, "R")));
        Assert.True(c.Status.V);
    }

    [Fact]
    public void MulOfIntegersIntoARealIsComputedAsReal()
    {
        var c = Run("MUL(100000,100000,R);", R);
        Assert.Equal(1.0e10f, Real(c, "R"));
        Assert.False(c.Status.V);
    }

    [Fact]
    public void TrigonometryWorksInRadians()
    {
        var c = Run("SIN(1.5707963,R)ACOS(0,S)ATAN(1,T);", R, ("S", AtomicType.Real), ("T", AtomicType.Real));
        Assert.Equal(1f, Real(c, "R"), 5);
        Assert.Equal((float)(Math.PI / 2), Real(c, "S"), 5);
        Assert.Equal((float)(Math.PI / 4), Real(c, "T"), 5);
    }

    [Fact]
    public void ArcSineAndArcCosineOutsideMinusOneToOneStoreNotANumber()
    {
        var c = Run("ASIN(2,R)ACOS(-1.5,S);", R, ("S", AtomicType.Real));
        Assert.True(float.IsNaN(Real(c, "R")));
        Assert.True(float.IsNaN(Real(c, "S")));
        Assert.True(c.Status.V);
    }

    [Fact]
    public void DegreesMultipliesBy180OverPiAndRadiansByPiOver180()
    {
        var c = Run("DEG(3.14159265,R)RAD(90,S)DEG(1,N);", R, ("S", AtomicType.Real), N);
        Assert.Equal(180f, Real(c, "R"), 3);
        Assert.Equal((float)(Math.PI / 2), Real(c, "S"), 5);
        Assert.Equal(57, Int(c, "N"));
    }

    [Theory]
    [InlineData("EXPT(2,10,N);", 1024)]
    [InlineData("EXPT(5,0,N);", 1)]
    [InlineData("EXPT(0,3,N);", 0)]
    [InlineData("EXPT(-2,3,N);", -8)]
    public void PowerFollowsXpyRules(string rung, long expected) => Assert.Equal(expected, Int(Run(rung, N), "N"));

    [Fact]
    public void NegativeBaseWithAFractionalExponentIsAMinorFault()
    {
        var c = Run("EXPT(-8,0.5,R);", R);
        Assert.True(c.Status.MinorFault);
        Assert.Equal(0f, Real(c, "R"));
    }

    [Fact]
    public void MaskEqualComparesOnlyTheMaskedBits()
    {
        var c = Run("MEQ(16#1234,16#00FF,16#5534)OTE(Out);", Out);
        Assert.True(Bool(c, "Out"));
        c = Run("MEQ(16#1234,16#00FF,16#5535)OTE(Out);", Out);
        Assert.False(Bool(c, "Out"));
    }

    [Fact]
    public void MaskEqualZeroFillsASintTag()
    {
        // A SINT holding -1 is 16#0000_00FF to MEQ, so it equals 255 under a full mask and not -1.
        var controller = new Controller(ControllerModel.L16ER);
        controller.Tags.Add(new Tag("S", AtomicType.Sint));
        controller.Tags.Add(new Tag("A", AtomicType.Bool));
        controller.Tags.Add(new Tag("B", AtomicType.Bool));
        var program = new Core.Program("MainProgram");
        var routine = new Routine("MainRoutine");
        routine.Rungs.Add(Rung.Parse("MEQ(S,-1,255)OTE(A);"));
        routine.Rungs.Add(Rung.Parse("MEQ(S,-1,-1)OTE(B);"));
        program.Routines.Add(routine);
        controller.Programs.Add(program);
        Assert.Empty(controller.Verify());
        At(controller, "S").SetInteger(-1);
        controller.GoToRun();
        At(controller, "S").SetInteger(-1);
        controller.Scan();
        Assert.True(Bool(controller, "A"));
        Assert.False(Bool(controller, "B"));
    }

    [Fact]
    public void MaskEqualRejectsRealOperands()
    {
        Assert.NotEmpty(VerifyErrors("MEQ(R,16#FF,0);", R));
        Assert.NotEmpty(VerifyErrors("MEQ(1,2.5,0);"));
    }

    [Theory]
    [InlineData("2 + 3 * 4", 14)]
    [InlineData("(2 + 3) * 4", 20)]
    [InlineData("-2 ** 2", -4)]
    [InlineData("2 ** 3 ** 2", 64)]
    [InlineData("7 MOD 4 + 1", 4)]
    [InlineData("10 - 4 - 3", 3)]
    [InlineData("1 OR 2 AND 3", 3)]
    [InlineData("6 XOR 3 AND 1", 7)]
    [InlineData("NOT(0)", -1)]
    [InlineData("ABS(-3) + SQRT(16)", 7)]
    [InlineData("SQR(-9)", 3)]
    [InlineData("16#FF AND 16#0F", 15)]
    [InlineData("7 / 2", 3)]
    public void ComputeFollowsTheOrderOfOperation(string expression, long expected) =>
        Assert.Equal(expected, Int(Run($"CPT(N,{expression});", N), "N"));

    [Fact]
    public void ComputeUsesRealArithmeticWhenAnyOperandOrTheDestIsReal()
    {
        var c = Run("CPT(N,7 / 2 + Zero)CPT(R,7 / 2);", N, R, ("Zero", AtomicType.Real));
        Assert.Equal(4, Int(c, "N")); // 3.5 rounded to even
        Assert.Equal(3.5f, Real(c, "R"));
    }

    [Fact]
    public void DegreesAndRadiansMakeTheExpressionReal() =>
        Assert.Equal(157, Int(Run("CPT(N,RAD(90) * 100);", N), "N"));

    [Fact]
    public void ComputeWithTrigonometryIsReal()
    {
        var c = Run("CPT(R,COS(0) / 2);", R);
        Assert.Equal(0.5f, Real(c, "R"));
    }

    [Fact]
    public void ComputeReadsTagsAndMembers()
    {
        var c = Run("TON(T,1500,0)CPT(N,T.PRE / 100 + Offset);", N, ("T", StructType.Timer), ("Offset", AtomicType.Dint));
        Assert.Equal(15, Int(c, "N"));
    }

    [Fact]
    public void ComputeOverflowWrapsWithAMinorFault()
    {
        var c = Run("CPT(N,2147483647 + 1);", N);
        Assert.Equal(int.MinValue, Int(c, "N"));
        Assert.True(c.Status.V);
    }

    [Theory]
    [InlineData("CMP(2>1&&3>1)OTE(B);")]
    [InlineData("CMP(2>1 || 3>1)OTE(B);")]
    [InlineData("CMP(2>1 ^^ 3>1)OTE(B);")]
    [InlineData("CMP(!(2>1))OTE(B);")]
    public void LogicalOperatorsAreRejectedWithStudio5000sMessage(string rung)
    {
        var errors = VerifyErrors(rung, ("B", AtomicType.Bool));
        Assert.Contains(errors, e => e.Contains("Logical operators (!, &&, ||, ^^) are not supported.", StringComparison.Ordinal));
    }

    [Fact]
    public void ComputeRejectsComparisonsAndBadExpressions()
    {
        Assert.NotEmpty(VerifyErrors("CPT(N,A > 1);", N, ("A", AtomicType.Dint)));
        Assert.NotEmpty(VerifyErrors("CPT(N,1 + );", N));
        Assert.NotEmpty(VerifyErrors("CPT(N,Missing + 1);", N));
    }

    [Theory]
    [InlineData("A + B > 4", true)]
    [InlineData("A * 2 = B + 1", true)]
    [InlineData("A <> 2", false)]
    [InlineData("A >= 3 OR B < 0", false)]
    [InlineData("A", true)]
    [InlineData("A - 2", false)]
    [InlineData("A = 2 AND 2", true)] // comparisons come after AND: A = (2 AND 2)
    [InlineData("B = 1 + 2", true)]
    public void CompareIsTrueWhenItsExpressionIs(string expression, bool expected)
    {
        var controller = new Controller(ControllerModel.L16ER);
        controller.Tags.Add(new Tag("A", AtomicType.Dint));
        controller.Tags.Add(new Tag("B", AtomicType.Dint));
        controller.Tags.Add(new Tag("Out", AtomicType.Bool));
        var program = new Core.Program("MainProgram");
        var routine = new Routine("MainRoutine");
        routine.Rungs.Add(Rung.Parse($"CMP({expression})OTE(Out);"));
        program.Routines.Add(routine);
        controller.Programs.Add(program);
        Assert.Empty(controller.Verify());
        controller.GoToRun();
        At(controller, "A").SetInteger(2);
        At(controller, "B").SetInteger(3);
        controller.Scan();
        Assert.Equal(expected, Bool(controller, "Out"));
    }
}
